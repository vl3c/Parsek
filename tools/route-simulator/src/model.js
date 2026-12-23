const TAU = 2 * Math.PI,
  KD = 21600,
  KY = 426 * KD;
// name: [parent, gm, radius m, air m, orbit radius m, longitude at start (deg), sphere of influence m, low height km, middle height km]
const B = {
  Sun: [null, 1.1723328e18, 2.616e8, 6e5, 0, 0, 1e13, 1e6, 2.5e6],
  Moho: ["Sun", 1.6860938e11, 2.5e5, 7e3, 5263138304, 265, 9646663, 30, 200],
  Eve: ["Sun", 8.1717302e12, 7e5, 9e4, 9832684544, 195, 85109365, 110, 500],
  Gilly: ["Eve", 8289449.8, 1.3e4, 7e3, 31.5e6, 141.6, 126123, 10, 30],
  Kerbin: ["Sun", 3.5316e12, 6e5, 7e4, 13599840256, 180, 84159286, 100, 500],
  Mun: ["Kerbin", 6.5138398e10, 2e5, 8e3, 12e6, 97.4, 2429559, 20, 200],
  Minmus: ["Kerbin", 1.7658e9, 6e4, 6e3, 47e6, 167.6, 2247428, 15, 60],
  Duna: ["Sun", 3.0136321e11, 3.2e5, 5e4, 20726155264, 315.5, 47921949, 60, 300],
  Ike: ["Duna", 1.8568369e10, 1.3e5, 1.3e4, 3.2e6, 97.4, 1049599, 20, 100],
  Dres: ["Sun", 2.1484489e10, 1.38e5, 6e3, 40839348203, 190, 32832840, 20, 150],
  Jool: ["Sun", 2.82528e14, 6e6, 2e5, 68773560320, 57.7, 2455985200, 250, 3000],
  Laythe: ["Jool", 1.962e12, 5e5, 5e4, 27184000, 180, 3723646, 70, 400],
  Vall: ["Jool", 2.074815e11, 3e5, 8e3, 43152000, 51.6, 2406401, 20, 250],
  Tylo: ["Jool", 2.82528e12, 6e5, 1.3e4, 68500000, 180, 10856518, 25, 500],
  Bop: ["Jool", 2.4868349e9, 6.5e4, 2.2e4, 128500000, 86.6, 1221061, 30, 70],
  Pol: ["Jool", 7.2170208e8, 4.4e4, 5e3, 179890000, 68.6, 1042139, 10, 40],
  Eeloo: ["Sun", 7.4410815e10, 2.1e5, 4e3, 90118820000, 130, 119082940, 15, 200],
};
const NAMES = Object.keys(B),
  o = (n) => {
    const b = B[n];
    return {
      n,
      par: b[0],
      mu: b[1],
      R: b[2],
      atm: b[3],
      a: b[4],
      l0: (b[5] * TAU) / 360,
      soi: b[6],
      lo: b[7],
      mid: b[8],
      T: b[0] ? TAU * Math.sqrt(b[4] ** 3 / B[b[0]][1]) : 0,
    };
  },
  O = {};
NAMES.forEach((n) => (O[n] = o(n)));
// A station in an orbit round the Sun, between Kerbin and Duna: a body without a pull of its own, which always shows its
// dock the same way. It is not in NAMES, so no list of planets offers it.
const DOT = "Sun station";
O[DOT] = { n: DOT, par: "Sun", mu: 1e3, R: 1, atm: 0, a: 17.2e9, l0: 1, soi: 1e3, lo: 0, mid: 0, T: TAU * Math.sqrt(17.2e9 ** 3 / B.Sun[1]) };
const the = (n) => (n == "Mun" || n == "Sun" || n == DOT ? "the " + n : n),
  The = (n) => (n == "Mun" || n == "Sun" || n == DOT ? "The " + n : n);
const hmin = (n) => Math.ceil(O[n].atm / 1e3 + (O[n].atm > 2e4 ? 10 : 3)),
  hmax = (n) => {
    const k = NAMES.filter((m) => O[m].par == n).map((m) => O[m].a);
    return Math.floor(Math.min(n == "Sun" ? 1e13 : 0.5 * O[n].soi, ...k.map((a) => 0.8 * a)) / 1e3 - O[n].R / 1e3);
  };
const per = (mu, a) => TAU * Math.sqrt((a * a * a) / mu),
  mod = (x, m) => ((x % m) + m) % m,
  near = (x, m) => {
    const e = mod(x, m);
    return e > m / 2 ? e - m : e;
  };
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
const AIR = ["Sun", "Eve", "Kerbin", "Duna", "Jool", "Laythe"];
function reach(c, p) {
  const f = (v) => per(c.mu, 1 / (2 / p.r - (v * v) / c.mu)),
    low = Math.sqrt(c.mu * (2 / p.r - 2 / (p.r + c.R + (AIR.includes(c.body) ? c.atm : 0))));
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
const up = (n) => {
  const l = [n];
  while (O[n].par) l.push((n = O[n].par));
  return l;
};
// laps that fill a wait: w = d + j*T seconds, laps between lo and hi seconds long
function fit(T, lo, hi, d) {
  d = mod(d, T);
  if (d < 1 || T - d < 1) return { w: 0, n: 0, Tp: 0 };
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
  const q = O[b],
    c = Math.sqrt(q.mu / r);
  if (q.par != anc) {
    const p = O[q.par];
    v = Math.abs(Math.sqrt(v * v + (2 * p.mu) / q.a) - Math.sqrt(p.mu / q.a));
  }
  return Math.sqrt(v * v + (2 * q.mu) / r) - c;
}
function cross(b1, h1, b2, h2) {
  const u1 = up(b1),
    u2 = up(b2),
    anc = u1.find((n) => u2.includes(n)),
    k1 = u1[u1.indexOf(anc) - 1] || null,
    k2 = u2[u2.indexOf(anc) - 1] || null,
    g = O[anc];
  const rA = O[b1].R + h1 * 1e3,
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
    m1: k1 && k1 != b1 ? b1 : null,
    m2: k2 && k2 != b2 ? b2 : null,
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
  c.turn = anc == "Sun" || (k1 && k2); // the whole flight is turned to follow the bodies
  c.syn = 1 / Math.abs(1 / c.T1 - 1 / c.T2);
  const el = (b, r) => per(O[b].mu, (r + 0.8 * O[b].soi) / 2);
  c.la = k1 ? [c.TA, el(b1, rA)] : [Math.min(c.T1, c.Tt), Math.max(c.T1, c.Tt)];
  c.lb = k2 ? [c.TB, el(b2, rB)] : [Math.min(c.T2, c.Tt), Math.max(c.T2, c.Tt)];
  const rel = (m) => 1 / Math.abs(1 / O[m].T - 1 / O[O[m].par].T);
  c.M1 = c.m1 ? rel(b1) : 0;
  c.M2 = c.m2 ? rel(b2) : 0;
  const v = (r) => Math.sqrt(g.mu * (2 / r - 1 / at)),
    vi1 = Math.abs(v(r1) - Math.sqrt(g.mu / r1)),
    vi2 = Math.abs(v(r2) - Math.sqrt(g.mu / r2));
  c.dv = burn(b1, rA, vi1, anc) + burn(b2, rB, vi2, anc);
  c.max = LIM * c.dv;
  // angles in the common frame; first moment the pair is in place
  c.w1 = TAU / c.T1;
  c.w2 = TAU / c.T2;
  c.a1 = k1 ? O[k1].l0 : 0;
  c.a2 = k2 ? O[k2].l0 : 2;
  if (c.turn) {
    const need = Math.PI - c.w2 * c.tau,
      now = c.a2 - c.a1,
      dw = c.w2 - c.w1;
    c.W0 = mod((need - now) / dw, c.syn);
  } else if (k2)
    c.W0 = mod((1.1 - c.a2) / c.w2, c.T2) - c.tau; // moon back at its recorded place on arrival
  else c.W0 = mod((1.1 - c.a1) / c.w1, c.T1);
  c.P = c.turn ? c.syn : k2 ? c.T2 : c.T1;
  c.p1 = c.m1 ? mod((2 - O[b1].l0) / (TAU / O[b1].T), c.M1) : 0;
  c.p2 = c.m2 ? mod((4 - O[b2].l0) / (TAU / O[b2].T), c.M2) : 0;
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
      S = z > 1e-6 ? (s - Math.sin(s)) / s ** 3 : z < -1e-6 ? (Math.sinh(s) - s) / s ** 3 : 1 / 6;
    y = r1 + r2 + (A * (z * S - 1)) / Math.sqrt(C);
    return y <= 0 ? -dt : ((y / C) ** 1.5 * S + A * Math.sqrt(y)) / Math.sqrt(mu) - dt;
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
// x: the start and end places when they are not two stations (see route.js)
function crossGen(c, due, ph, x) {
  x = x || { TA: c.TA, TB: c.TB, s0: 0, e0: ph, up: 0, dn: 0 };
  let j = Math.max(0, Math.floor((due - c.W0) / c.P));
  for (let z = 0; z < 400; z++, j++) {
    const W = c.W0 + j * c.P;
    let G = [];
    const done = (g, e, q) => {
      const N = { w: 0, n: 0, Tp: 0 },
        a = x.TA ? fit(x.TA, c.la[0], c.la[1], g - x.up - x.s0) : N,
        L = g - x.up - a.w;
      if (L < due - 1) return null;
      const b = x.TB ? fit(x.TB, c.lb[0], c.lb[1], x.e0 - x.dn - e) : N;
      return { L, G: g, E: e, dock: e + b.w + x.dn, n: a.n, Tp: a.Tp, nb: b.n, Tb: b.Tp, x: q, ok: true };
    };
    if (!c.M1 && !c.M2) {
      const r = done(W, W + c.tau, 0);
      if (r) return r;
      continue;
    }
    const w = c.syn * 0.2,
      Gs = [],
      Es = [],
      all = [],
      N = 24;
    if (c.M1) {
      const s = Math.max(c.M1, (2 * w) / N);
      for (let g = W - w + mod(c.p1 - (W - w), c.M1); g < W + w; g += Math.max(1, Math.round(s / c.M1)) * c.M1)
        Gs.push(g);
      const g0 = W + near(c.p1 - W, c.M1);
      for (let i = -3; i <= 3; i++) Gs.push(g0 + i * c.M1);
    }
    const F = W + c.tau;
    if (c.M2) {
      const e0 = F + near(c.p2 - F, c.M2);
      for (let i = -12; i <= 12; i++) {
        const e = e0 + i * c.M2;
        if (Math.abs(e - F) < 0.35 * c.tau) Es.push(e);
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
        const [e, x] = best((e) => (e > g + 0.3 * c.tau ? trip(c, g, e) : 1e9), g + c.tau, 0.2 * c.tau);
        add(g, e, x);
      }
    else
      for (const e of Es) {
        const [g, x] = best((g) => (e > g + 0.3 * c.tau ? trip(c, g, e) : 1e9), e - c.tau, 0.2 * c.tau);
        add(g, e, x);
      }
    // the cheapest path of this window that has the moons in place: a new path to another planet is outside the 2% limit
    const q = all.sort((a, b) => a[0] - b[0] || a[1] - b[1])[0],
      r = q && done(q[2], q[1], q[0]);
    if (r) return r;
  }
  return null;
}
function crossExact(c, due, ph, maxw = 400) {
  const tP = c.P * TOL;
  let j = Math.max(0, Math.floor((due - c.W0 - tP) / c.P));
  for (let z = 0; z < maxw; z++, j++) {
    const W = c.W0 + j * c.P,
      a = Math.max(W - tP, due),
      e = W + tP;
    const step = c.m1 ? c.M1 : 1e99;
    for (let g0 = c.m1 ? a - 2 * c.M1 * TOL + mod(c.p1 - (a - 2 * c.M1 * TOL), c.M1) : 0; g0 < e + c.P; g0 += step) {
      const lo = c.m1 ? Math.max(a, g0 - c.M1 * TOL) : a,
        hi = c.m1 ? Math.min(e, g0 + c.M1 * TOL) : e;
      if (c.m1 && g0 - c.M1 * TOL > e) break;
      for (let k = Math.ceil(lo / c.TA); k * c.TA <= hi; k++) {
        const G = k * c.TA,
          E = G + c.tau;
        if (c.m2 && Math.abs(near(E - c.p2, c.M2)) > c.M2 * TOL) {
          const s = mod(c.p2 - c.M2 * TOL - E, c.M2);
          if (s > c.TA) k += Math.floor(s / c.TA) - 1;
          continue;
        }
        const x = near(E - ph, c.TB);
        if (Math.abs(x) <= c.TB * TOL) return { L: G, G, E: E - x, dock: E - x, n: 0, nb: 0, x: 0, ok: true };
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
const gen = (c, d, p) => (c.kind == "same" ? sameGen : c.kind == "pad" ? padGen : crossGen)(c, d, p),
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
// ---- the ground: seconds per turn of each body
const TROT = {
  Sun: 432000,
  Moho: 1210000,
  Eve: 80500,
  Gilly: 28255,
  Kerbin: 21549.425,
  Mun: 138984.4,
  Minmus: 40400,
  Duna: 65517.859,
  Ike: 65517.862,
  Dres: 34800,
  Jool: 36000,
  Laythe: 52980.88,
  Vall: 105962.09,
  Tylo: 211926.36,
  Bop: 544507.43,
  Pol: 901902.62,
  Eeloo: 19460,
  [DOT]: O[DOT].T,
};
const locked = (b) => !!O[b].par && Math.abs(TROT[b] / O[b].T - 1) < 2e-3,
  rot = (b) => (locked(b) ? O[b].T : TROT[b]),
  hasGround = (b) => b != "Sun" && b != "Jool";
