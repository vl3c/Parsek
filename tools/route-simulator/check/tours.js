// Finds the launches of the tours on the page (src/tours.json): slingshots past planets, and a pass by three moons of Jool.
// One recorded flight without a burn at a slingshot, or with one where every flight without it is far dearer (BURN), then its replays: every launch with a corner of at most 10 degrees, and
// the best one when none comes within 20 years (docs/dev/route-and-loop-rules.md, "Rare alignments").
//   node check/tours.js          write src/tours.json (about three minutes)
//   node check/tours.js eve-duna one tour, on the screen only
const fs = require("fs"),
  path = require("path"),
  { execFile } = require("child_process");
const SRC = path.join(__dirname, "..", "src");
require("./rules.js")("model.js");
const D = 21600,
  YR = O.Kerbin.T,
  CLEAN = 10, // degrees
  SPEED = 1000, // m/s, all edges together
  WEAK = 5, // degrees
  WAIT = 20 * YR,
  SPAN = 90 * YR,
  wrap = (a) => mod(a + Math.PI, TAU) - Math.PI,
  ang = (b, t) => O[b].l0 + (TAU * t) / O[b].T,
  mu = O.Sun.mu;
// speeds against the two planets, as length and direction, of the path from one to the other
function arc(a, b, g, e) {
  const A = ang(a, g),
    m = lamb(mu, O[a].a, O[b].a, ang(b, e) - A, e - g),
    va = Math.sqrt(mu / O[a].a),
    vb = Math.sqrt(mu / O[b].a),
    q = ang(b, e) - A,
    x = [m[0][0], m[0][1] - va],
    y = [m[1][0] + vb * Math.sin(q), m[1][1] - vb * Math.cos(q)];
  return [Math.hypot(...x), Math.atan2(x[1], x[0]) + A, Math.hypot(...y), Math.atan2(y[1], y[0]) + A];
}
const low = (b) => O[b].R + Math.max(O[b].atm, 1e4) * 1.1,
  most = (b, v) => 2 * Math.asin(1 / (1 + (low(b) * v * v) / O[b].mu)),
  gap = (v, w, h) => Math.sqrt((v - w) ** 2 + v * w * (2 * Math.sin(h / 2)) ** 2);
// Whether the recorded flight may burn at a slingshot. Without a burn no path past Eve and Duna reaches Jool for less than about 2,600 m/s
// at Kerbin, and flying there straight costs 1,980.
let BURN = false;
// the burn that leaves a low orbit of Kerbin with the speed v far out
const leave = (v) => Math.sqrt(v * v + (2 * O.Kerbin.mu) / 7e5) - Math.sqrt(O.Kerbin.mu / 7e5);
// what does not fit at a slingshot: against a free one (no recording yet), or against the recorded one, turned as a whole
function off(b, v, a, w, c, rec) {
  const d = wrap(c - a);
  if (rec) {
    const h = Math.abs(wrap(d - rec[2])) / 2;
    return gap(v, rec[0], h) + gap(w, rec[1], h);
  }
  const s = Math.min(v, w),
    bad = 60 * s * Math.max(Math.abs(d) - most(b, s), 0);
  if (!BURN) return 3 * Math.abs(v - w) + bad + (Math.abs(d) < 0.12 ? 300 : 0);
  // a burn at the lowest point, not nearer than 10 km above the air
  const lo = O[b].R + Math.max(O[b].atm, 1e4) + 1e4,
    p = lowest(O[b].mu, v, w, Math.abs(d), lo, O[b].soi);
  return Math.abs(p.burn) + (p.r < lo * 1.0001 ? 60 * s * Math.max(0, Math.abs(d) - Math.asin(1 / (1 + (lo * v * v) / O[b].mu)) - Math.asin(1 / (1 + (lo * w * w) / O[b].mu))) : 0);
}
function price(q, t, rec) {
  let s = 0,
    p = null;
  for (let i = 0; i + 1 < q.length; i++) {
    if (t[i + 1] - t[i] < 40 * D) return 1e9;
    const m = arc(q[i], q[i + 1], t[i], t[i + 1]);
    if (!i) s += rec ? Math.abs(m[0] - rec.dep) : BURN ? leave(m[0]) : m[0];
    else s += off(q[i], p[2], p[3], m[0], m[1], rec && rec.fly[i - 1]);
    p = m;
  }
  return s + (rec ? Math.abs(p[2] - rec.arr) : (BURN ? 0.15 : 0.3) * p[2]);
}
function look(q, t) {
  const m = q.slice(1).map((b, i) => arc(q[i], b, t[i], t[i + 1]));
  return {
    dep: m[0][0],
    fly: m.slice(1).map((w, i) => [m[i][2], w[0], wrap(w[1] - m[i][3]), m[i][3], w[1]]),
    arr: m[m.length - 1][2],
  };
}
// f made as small as it gets from t on, moving one moment at a time, or two together (both), those in hold not at all
const polish = (f, t, w, hold = [], both = false) => {
  const go = t.flatMap((_, i) => [[i, i], ...(both ? t.map((_, j) => [i, j]).slice(i + 1) : [])]).filter((m) => !m.some((i) => hold.includes(i)));
  t = [...t];
  let p = f(t);
  for (let s = w; s > 60; s /= 2)
    for (let z = 0; z < 6; z++) {
      const was = p;
      for (const [i, j] of go)
        for (const [a, b] of i == j ? [[-s, 0], [s, 0]] : [[-s, -s], [s, s], [-s, s], [s, -s]]) {
          const u = [...t];
          u[i] += a;
          u[j] += b;
          const v = f(u);
          if (v < p) {
            p = v;
            t = u;
          }
        }
      if (p == was) break;
    }
  return t;
};
// all launches of q between two moments: the best way on from each, on a grid of four days, then made exact
function sweep(q, S, from, to, rec) {
  const H = 4 * D,
    N = Math.ceil((to - from) / H),
    M = N + S.reduce((a, s) => a + s[1], 0) / 4,
    A = S.map(([lo, hi, st], i) => {
      const n = Math.floor((hi - lo) / st) + 1,
        x = [0, 1, 2, 3].map(() => new Float32Array(M * n).fill(1e6));
      const first = S.slice(0, i).reduce((a, s) => a + s[0], 0) / 4,
        last = i ? N + S.slice(0, i).reduce((a, s) => a + s[1], 0) / 4 : N;
      for (let g = first; g < last; g++)
        for (let k = 0; k < n; k++) arc(q[i], q[i + 1], from + g * H, from + g * H + (lo + k * st) * D).forEach((v, j) => (x[j][g * n + k] = v));
      return { lo, st, n, x };
    });
  // from the end backwards: F[i][g*n+k] is the price of flying arc i from g with flight time k, and all after it
  let F = null;
  const nx = [];
  for (let i = S.length - 1; i >= 0; i--) {
    const a = A[i],
      G = new Float32Array(M * a.n).fill(1e9),
      J = new Int16Array(M * a.n);
    for (let g = 0; g < M; g++)
      for (let k = 0; k < a.n; k++) {
        const z = g * a.n + k,
          v = a.x[2][z];
        if (v > 9e5) continue;
        const own = i ? 0 : rec ? Math.abs(a.x[0][z] - rec.dep) : BURN ? leave(a.x[0][z]) : a.x[0][z];
        if (i == S.length - 1) {
          G[z] = own + (rec ? Math.abs(v - rec.arr) : (BURN ? 0.15 : 0.3) * v);
          continue;
        }
        const e = g + (a.lo + k * a.st) / 4,
          b = A[i + 1];
        if (e >= M) continue;
        let m = 1e9;
        for (let j = 0; j < b.n; j++) {
          const y = e * b.n + j,
            f = F[y];
          if (f >= m) continue;
          const p = f + off(q[i + 1], v, a.x[3][z], b.x[0][y], b.x[1][y], rec && rec.fly[i]);
          if (p < m) {
            m = p;
            J[z] = j;
          }
        }
        G[z] = m + own;
      }
    nx[i] = J;
    F = G;
  }
  const n = A[0].n,
    B = Array.from({ length: N }, (_, g) => {
      let m = 0;
      for (let k = 1; k < n; k++) if (F[g * n + k] < F[g * n + m]) m = k;
      return [F[g * n + m], m];
    }),
    W = 20,
    o = [];
  for (let g = 0; g < N; g++) {
    let ok = B[g][0] < 1e5;
    for (let j = Math.max(0, g - W); ok && j < Math.min(N, g + W); j++) ok = B[j][0] >= B[g][0];
    if (!ok) continue;
    const t = [from + g * H];
    for (let i = 0, k = B[g][1], e = g; i < S.length; i++) {
      t.push(t[i] + (A[i].lo + k * A[i].st) * D);
      const y = e * A[i].n + k;
      e += (A[i].lo + k * A[i].st) / 4;
      k = nx[i][y];
    }
    const u = polish((t) => price(q, t, rec), t, 2 * D);
    o.push({ t: u, p: price(q, u, rec) });
  }
  return o;
}
// the rule: every clean launch, or the best one of 10 years
function pick(L, at) {
  const o = [];
  L.sort((a, b) => a.t[0] - b.t[0]);
  for (let t = at, last = at; ; ) {
    const w = L.filter((l) => l.t[0] > t && l.t[0] <= last + WAIT);
    if (!w.length) return o;
    const y = w.find((l) => l.c <= CLEAN && l.p <= SPEED);
    // the search ends before these 20 years do, so the best one may not be in it
    if (!y && last + WAIT > L[L.length - 1].t[0]) return o;
    const x = y || w.reduce((a, b) => (b.p < a.p ? b : a));
    o.push(x);
    last = x.t[0];
    t = last + 400 * D; // one launch a year is enough
  }
}
const deg = (a) => (a * 180) / Math.PI;
// ---- slingshots past planets. moon: a moon of the planet at place `at` of the list, which the ship passes on its way out
function planets(q, S, moon) {
  const pass = (t, rec) => {
    if (!moon) return t;
    const m = O[moon.b];
    for (let z = 0; z < 8; z++) {
      const h = bend(q[moon.at], look(q, t).fly[moon.at - 1], rec),
        x = reachAt(h, m.a),
        T1 = 1 / (1 / m.T);
      t = [...t];
      t[moon.at] += (wrap(h.w + h.s * x.nu - ang(moon.b, t[moon.at] + x.t)) / TAU) * T1;
      t = polish((t) => price(q, t, rec), t, rec ? D / 2 : 8 * D, [moon.at], !rec);
    }
    return t;
  };
  // the cheapest flight of 100 years, the way past the moon included
  const r0 = sweep(q, S, 0, 100 * YR, null)
      .sort((a, b) => a.p - b.p)
      .slice(0, 20)
      .map(({ t }) => pass(polish((t) => price(q, t, null), t, 32 * D, [], true), null))
      .filter((t) => t.every((x) => x > 0))
      .reduce((a, b) => (price(q, b, null) < price(q, a, null) ? b : a)),
    rec = look(q, r0),
    // a pass that turned the recorded path by less than WEAK is left out of the replays, and the moon it went past with it
    weak = rec.fly.map((f) => deg(Math.abs(f[2])) < WEAK);
  const left = q.slice(1, -1).flatMap((b, i) => (weak[i] ? [[b, +deg(Math.abs(rec.fly[i][2])).toFixed(1), ...(moon && moon.at == i + 1 ? [moon.b] : [])]] : []));
  if (moon && weak[moon.at - 1]) moon = null;
  else if (moon) moon = { ...moon, at: moon.at - weak.slice(0, moon.at).filter(Boolean).length };
  const kept = (a) => a.filter((_, i) => !i || i > weak.length || !weak[i - 1]),
    t0 = kept(r0),
    fly = rec.fly.filter((_, i) => !weak[i]),
    // the arcs before and after a pass that is left out become one
    S1 = S.reduce((a, s, i) => (i && weak[i - 1] ? [...a.slice(0, -1), [a[a.length - 1][0] + s[0], a[a.length - 1][1] + s[1], Math.max(a[a.length - 1][2], s[2])]] : [...a, s]), []);
  q = kept(q);
  const rec1 = { ...rec, fly },
    L = sweep(q, S1, r0[0] + 100 * D, r0[0] + SPAN + 15 * YR, rec1).map(({ t }) => {
      t = pass(t, rec1);
      const f = look(q, t).fly;
      return { t, p: price(q, t, rec1), c: Math.max(...f.map((x, i) => deg(Math.abs(wrap(x[2] - fly[i][2])) / 2))) };
    });
  return { q, by: moon && [moon.b], left, rec: t0, fly: fly.map((f) => f.slice(0, 3)), dep: rec.dep, arr: rec.arr, L: pick(L, r0[0]), all: L };
}
// the path near a planet: e, a, the angle w of its lowest point and the side s it goes round. The recorded shape, turned so that
// what does not fit is shared by the way in and the way out.
function bend(b, f, rec) {
  const g = rec ? rec.fly.find((x) => x.b == b) || rec.fly[0] : f,
    d = g[2],
    v = (g[0] + g[1]) / 2,
    s = Math.sign(d);
  return { e: 1 / Math.sin(Math.abs(d) / 2), a: O[b].mu / v ** 2, w: f[3] + wrap(f[4] - f[3]) / 2 - (s * Math.PI) / 2, s };
}
// when the ship is r away from the planet, after its lowest point, and how far round it is then
function reachAt({ e, a, b }, r) {
  const F = Math.acosh((r / a + 1) / e);
  return { t: (e * Math.sinh(F) - F) * Math.sqrt(a ** 3 / (b || O.Duna.mu)), nu: 2 * Math.atan(Math.sqrt((e + 1) / (e - 1)) * Math.tanh(F / 2)) };
}
// ---- past two moons of Jool on the way in, round Jool, and on the way out to the third one, M[0]
function moons(M) {
  const J = O.Jool,
    c = cross("Kerbin", 100, "Jool", 3000),
    // the arc of a window that arrives near `e`: the cheapest launch for it
    launch = (e) => {
      const f = (g) => arc("Kerbin", "Jool", g, e),
        [g] = best((g) => f(g)[0] + f(g)[2], e - c.tau, 0.2 * c.tau);
      return { g, m: f(g) };
    },
    shape = (r, v, s) => {
      const a = J.mu / v ** 2,
        h = { e: 1 + r / a, a, b: J.mu, s, r };
      h.x = M.map((n, i) => {
        const x = reachAt(h, O[n].a);
        return i ? x : { t: -x.t, nu: -x.nu };
      });
      return h;
    },
    // how far the moons are from the path that is lowest at t, when it is turned to fit them best
    miss = (h, t) => {
      const w = M.map((n, i) => ang(n, t - h.x[i].t) + h.s * h.x[i].nu),
        d = w.map((q) => wrap(q - w[0])),
        lo = Math.min(...d),
        hi = Math.max(...d);
      return { d: (hi - lo) / 2, w: w[0] + (hi + lo) / 2 };
    },
    side = (h, w) => w - h.s * Math.acos(-1 / h.e) + Math.PI;
  let b = null;
  for (let z = 0; z < 60; z++) {
    const W = c.W0 + z * c.P + c.tau,
      { m } = launch(W);
    for (const s of [1])
      for (let r = 7e6; r <= 2.4e7; r += 2.5e5) {
        const h = shape(r, m[2], s);
        for (let t = W - O.Tylo.T / 2; t < W + O.Tylo.T / 2; t += 1500) {
          const q = miss(h, t);
          if (q.d > 0.07) continue;
          const k = Math.abs(wrap(side(h, q.w) - m[3])),
            p = k + 4 * q.d;
          if (!b || p < b.p) b = { p, t, h, z, k, ...q };
        }
      }
  }
  // the recorded flight made exact, then its replays: the same pass, one of Tylo's laps for each window
  const near0 = (h, t, w) => best((t) => miss(h, t).d, t, w)[0],
    rl = launch(b.t),
    L = [];
  for (let z = b.z + 1; z < b.z + 110; z++) {
    const W = c.W0 + z * c.P + c.tau;
    let x = null;
    for (let k = -1; k <= 1; k++) {
      const t = near0(b.h, b.t + (Math.round((W - b.t) / O.Tylo.T) + k) * O.Tylo.T, 6000),
        { g, m } = launch(t),
        q = miss(b.h, t),
        d = wrap(m[3] - side(b.h, q.w));
      const p = Math.abs(m[0] - rl.m[0]) + gap(m[2], rl.m[2], Math.abs(d));
      if (!x || p < x.p) x = { t: [g, t, t - b.h.x[0].t], w: q.w, c: deg(Math.abs(d)), p, off: deg(q.d) };
    }
    L.push(x);
  }
  return { q: ["Kerbin", "Jool"], M, rec: [rl.g, b.t, b.t - b.h.x[0].t], fly: [], way: { e: b.h.e, a: b.h.a, s: b.h.s, r: b.h.r }, k: deg(b.k), d: deg(b.d), dep: rl.m[0], arr: rl.m[2], L: pick(L, rl.g), all: L };
}
const TOURS = {
  "eve-duna": () => planets(["Kerbin", "Eve", "Duna"], [[80, 300, 4], [120, 480, 8]]),
  "eve-duna-jool": () => (BURN = true) && planets(["Kerbin", "Eve", "Duna", "Jool"], [[80, 300, 4], [80, 480, 8], [500, 2100, 20]], { b: "Ike", at: 2 }),
  "jool-moons": () => moons(["Tylo", "Vall", "Laythe"]),
};
if (process.argv[2] == "--one") {
  const r = TOURS[process.argv[3]](),
    n = (x) => +x.toPrecision(7);
  process.stdout.write(
    JSON.stringify({
      q: r.q,
      ...(r.by ? { by: r.by } : {}),
      ...(r.left && r.left.length ? { left: r.left } : {}),
      ...(r.M ? { M: r.M, way: { e: n(r.way.e), a: n(r.way.a), s: r.way.s, r: r.way.r } } : {}),
      rec: r.rec.map(Math.round),
      fly: r.fly.map((f) => f.map(n)),
      L: r.L.map((l) => ({ t: l.t.map(Math.round), c: +l.c.toFixed(1), p: Math.round(l.p), ...(l.w == null ? {} : { w: n(l.w) }) })),
    }),
  );
} else if (process.argv[2]) {
  const r = TOURS[process.argv[2]](),
    y = (t) => (t / YR).toFixed(1);
  console.log("recorded", y(r.rec[0]), r.rec.slice(1).map((t, i) => Math.round((t - r.rec[i]) / D)), r.fly.map((f) => [f[0] | 0, f[1] | 0, Math.round(deg(f[2]))]), r.dep | 0, r.arr | 0, r.way || "", r.k || "", r.d || "");
  console.log("flown", r.L.map((l) => `${y(l.t[0])}: ${l.c.toFixed(1)} deg, ${l.p | 0} m/s, days ${l.t.slice(1).map((t, i) => Math.round((t - l.t[i]) / D))}${l.off ? " moons off " + l.off.toFixed(1) : ""}`).join("\n  "));
} else {
  const names = Object.keys(TOURS),
    out = {};
  for (const n of names)
    execFile(process.execPath, [__filename, "--one", n], (e, o) => {
      if (e) throw e;
      out[n] = JSON.parse(o);
      if (Object.keys(out).length < names.length) return;
      fs.writeFileSync(path.join(SRC, "tours.json"), JSON.stringify(Object.fromEntries(names.map((n) => [n, out[n]]))) + "\n");
      console.log("wrote src/tours.json");
    });
}
