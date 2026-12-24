// The real orbits (tilted and stretched) of the stock system and of Outer Planets Mod, for checking the flat, round
// picture of the page. const {system} = require("./orbits.js"); const S = system("stock") or system("opm").
// Vectors are [x, y, z] in metres and m/s, z out of the plane of Kerbin's orbit, seen from the body named.
const fs = require("fs"),
  path = require("path");
const TAU = 2 * Math.PI,
  RAD = Math.PI / 180,
  G0 = 9.80665,
  KD = 21600,
  KY = 426 * KD;
const mod = (x, m) => ((x % m) + m) % m,
  dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2],
  len = (a) => Math.hypot(a[0], a[1], a[2]),
  sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]],
  add = (a, b) => [a[0] + b[0], a[1] + b[1], a[2] + b[2]],
  mul = (a, k) => [a[0] * k, a[1] * k, a[2] * k],
  crossv = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]],
  angle = (a, b) => Math.atan2(len(crossv(a, b)), dot(a, b)); // 0 to pi
function system(name) {
  const D = JSON.parse(fs.readFileSync(path.join(__dirname, "..", "src", "bodies.json"), "utf8")),
    B = {};
  for (const [n, q] of Object.entries(name == "opm" ? { ...D.stock, ...D.opm } : D.stock))
    B[n] = { epoch: 0, ...q, n, mu: q.gm || q.g * G0 * q.R ** 2 };
  for (const q of Object.values(B)) {
    if (!q.par) continue;
    const p = B[q.par];
    q.T = TAU * Math.sqrt(q.a ** 3 / p.mu);
    q.soi = q.soi || q.a * (q.mu / p.mu) ** 0.4;
    // stock sets rotationPeriod to the orbit's period when tidallyLocked
    q.rot = q.rot || q.T;
    Object.assign(q, frame(q));
  }
  return Object.assign(B, {});
}
function frame({ inc, lan, arg }) {
  const [i, O, w] = [inc * RAD, lan * RAD, arg * RAD],
    [ci, si, cO, sO, cw, sw] = [Math.cos(i), Math.sin(i), Math.cos(O), Math.sin(O), Math.cos(w), Math.sin(w)];
  return {
    P: [cO * cw - sO * sw * ci, sO * cw + cO * sw * ci, sw * si],
    Q: [-cO * sw - sO * cw * ci, -sO * sw + cO * cw * ci, cw * si],
    N: [sO * si, -cO * si, ci],
  };
}
function kepler(M, e) {
  M = mod(M + Math.PI, TAU) - Math.PI;
  let E = e < 0.8 ? M : Math.sign(M) * Math.PI || 1e-9;
  for (let z = 0; z < 60; z++) {
    const d = (E - e * Math.sin(E) - M) / (1 - e * Math.cos(E));
    E -= d;
    if (Math.abs(d) < 1e-13) break;
  }
  return E;
}
// place and speed at time t of anything with { a, e, M0, epoch, P, Q } round a body with gravity mu
function onOrbit(q, mu, t) {
  const n = Math.sqrt(mu / q.a ** 3),
    E = kepler(q.M0 + n * (t - (q.epoch || 0)), q.e),
    s = Math.sqrt(1 - q.e * q.e),
    r = q.a * (1 - q.e * Math.cos(E)),
    x = q.a * (Math.cos(E) - q.e),
    y = q.a * s * Math.sin(E),
    vx = (-q.a * q.a * n * Math.sin(E)) / r,
    vy = (q.a * q.a * n * s * Math.cos(E)) / r;
  return [add(mul(q.P, x), mul(q.Q, y)), add(mul(q.P, vx), mul(q.Q, vy))];
}
// a body seen from its parent
const state = (S, n, t) => onOrbit(S[n], S[S[n].par].mu, t);
// flight time -> speeds at both ends, one way round (long: more than half way), less than one full lap
function lambert(mu, r1, r2, dt, long) {
  const n1 = len(r1),
    n2 = len(r2),
    c = Math.max(-1, Math.min(1, dot(r1, r2) / n1 / n2)),
    A = (long ? -1 : 1) * Math.sqrt(n1 * n2 * (1 + c));
  if (Math.abs(A) < 1e-6 * Math.sqrt(n1 * n2)) return null;
  const f = (z) => {
    const s = Math.sqrt(Math.abs(z)),
      C = z > 1e-6 ? (1 - Math.cos(s)) / z : z < -1e-6 ? (Math.cosh(s) - 1) / -z : 0.5 - z / 24,
      K = z > 1e-6 ? (s - Math.sin(s)) / s ** 3 : z < -1e-6 ? (Math.sinh(s) - s) / s ** 3 : 1 / 6 - z / 120,
      y = n1 + n2 + (A * (z * K - 1)) / Math.sqrt(C);
    return y < 0 ? [-1, y] : [((y / C) ** 1.5 * K + A * Math.sqrt(y)) / Math.sqrt(mu) - dt, y];
  };
  let lo = -400,
    hi = TAU * TAU * (1 - 1e-9);
  for (let i = 0; i < 90; i++) {
    const m = (lo + hi) / 2;
    if (f(m)[0] < 0) lo = m;
    else hi = m;
  }
  const y = f(hi)[1],
    F = 1 - y / n1,
    g = A * Math.sqrt(y / mu),
    gd = 1 - y / n2;
  return [mul(sub(r2, mul(r1, F)), 1 / g), mul(sub(mul(r2, gd), r1), 1 / g)];
}
// the short or the long way: the one that goes round with the planets
function transfer(mu, r1, r2, dt, up = [0, 0, 1]) {
  return lambert(mu, r1, r2, dt, dot(crossv(r1, r2), up) < 0);
}
// the burn between a round orbit at radius r and a speed v at the edge of the body's space (edge: false = far away)
function burn(S, n, r, v, edge = true) {
  const q = S[n];
  return Math.sqrt(v * v + (2 * q.mu) / r - (edge && isFinite(q.soi) ? (2 * q.mu) / q.soi : 0)) - Math.sqrt(q.mu / r);
}
// a trip between two bodies round the same parent: leaves body a at t from height ha (km), arrives at b after dt
function trip(S, a, b, t, dt, ha = S[a].low, hb = S[b].low) {
  const mu = S[S[a].par].mu,
    [r1, v1] = state(S, a, t),
    [r2, v2] = state(S, b, t + dt),
    q = transfer(mu, r1, r2, dt);
  if (!q) return null;
  const out = sub(q[0], v1),
    into = sub(q[1], v2),
    d1 = burn(S, a, S[a].R + ha * 1e3, len(out)),
    d2 = burn(S, b, S[b].R + hb * 1e3, len(into));
  return { dv: d1 + d2, d1, d2, out, into, t, dt };
}
const syn = (S, a, b) => 1 / Math.abs(1 / S[a].T - 1 / S[b].T),
  hohmann = (S, a, b) => Math.PI * Math.sqrt(((S[a].a + S[b].a) / 2) ** 3 / S[S[a].par].mu);
// the cheapest trip that leaves between t0 and t1 (default: one window from t0)
function window_(S, a, b, t0, t1 = t0 + syn(S, a, b), lo = 0.5, hi = 1.6) {
  const H = hohmann(S, a, b),
    N = 40,
    K = 24;
  let best = null;
  for (let i = 0; i <= N; i++)
    for (let k = 0; k <= K; k++) {
      const q = trip(S, a, b, t0 + ((t1 - t0) * i) / N, H * (lo + ((hi - lo) * k) / K));
      if (q && (!best || q.dv < best.dv)) best = q;
    }
  let s = [(t1 - t0) / N, (H * (hi - lo)) / K];
  while (s[0] > 60 || s[1] > 60) {
    let m = null;
    for (const x of [-1, 0, 1])
      for (const y of [-1, 0, 1]) {
        const t = best.t + x * s[0],
          d = best.dt + y * s[1];
        if ((!x && !y) || t < t0 || t > t1 || d < 0.2 * H) continue;
        const q = trip(S, a, b, t, d);
        if (q && q.dv < best.dv - 1e-9 && (!m || q.dv < m.dv)) m = q;
      }
    if (m) best = m;
    else s = s.map((v) => v / 2);
  }
  return best;
}
module.exports = { system, state, onOrbit, frame, kepler, lambert, transfer, burn, trip, window: window_, syn, hohmann, TAU, RAD, KD, KY, mod, dot, len, sub, add, mul, cross: crossv, angle };
if (require.main === module)
  for (const s of ["stock", "opm"]) {
    const S = system(s);
    for (const n of s == "stock" ? ["Moho", "Eve", "Duna", "Dres", "Jool", "Eeloo"] : ["Sarnus", "Urlum", "Neidon", "Plock"])
      for (let k = 0, t = 0; k < 3; k++) {
        const w = window_(S, "Kerbin", n, t);
        console.log(s, n, `year ${(w.t / KY).toFixed(2)} flies ${(w.dt / KY).toFixed(2)} y, ${w.dv.toFixed(0)} m/s (${w.d1.toFixed(0)} + ${w.d2.toFixed(0)}), window every ${(syn(S, "Kerbin", n) / KY).toFixed(2)} y`);
        t = w.t + syn(S, "Kerbin", n) * 0.5;
      }
  }
