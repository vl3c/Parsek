// Finds the launches of the tours on the page (src/tours.json): slingshots past planets, and a pass by three moons of Jool.
// One recorded flight that needs no burn at a slingshot, then its replays: every launch with a corner of at most 10 degrees, and
// the best one when none comes within 10 years (docs/dev/route-and-loop-rules.md, "Rare alignments").
//   node check/tours.js          write src/tours.json (about a minute)
//   node check/tours.js eve-duna one tour, on the screen only
const fs = require("fs"),
  path = require("path"),
  { execFile } = require("child_process");
const SRC = path.join(__dirname, "..", "src");
eval(fs.readFileSync(path.join(SRC, "model.js"), "utf8").replace(/^(const|let) /gm, "var "));
const D = 21600,
  YR = O.Kerbin.T,
  CLEAN = 10,
  WAIT = 10 * YR,
  SPAN = 60 * YR,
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
// what does not fit at a slingshot: against a free one (no recording yet), or against the recorded one, turned as a whole
function off(b, v, a, w, c, rec) {
  const d = wrap(c - a);
  if (rec) {
    const h = Math.abs(wrap(d - rec[2])) / 2;
    return gap(v, rec[0], h) + gap(w, rec[1], h);
  }
  const s = Math.min(v, w);
  return 3 * Math.abs(v - w) + 3 * s * Math.max(Math.abs(d) - most(b, s), 0) + (Math.abs(d) < 0.12 ? 300 : 0);
}
function price(q, t, rec) {
  let s = 0,
    p = null;
  for (let i = 0; i + 1 < q.length; i++) {
    if (t[i + 1] - t[i] < 40 * D) return 1e9;
    const m = arc(q[i], q[i + 1], t[i], t[i + 1]);
    if (!i) s += rec ? Math.abs(m[0] - rec.dep) : m[0];
    else s += off(q[i], p[2], p[3], m[0], m[1], rec && rec.fly[i - 1]);
    p = m;
  }
  return s + (rec ? Math.abs(p[2] - rec.arr) : 0.3 * p[2]);
}
function look(q, t) {
  const m = q.slice(1).map((b, i) => arc(q[i], b, t[i], t[i + 1]));
  return {
    dep: m[0][0],
    fly: m.slice(1).map((w, i) => [m[i][2], w[0], wrap(w[1] - m[i][3]), m[i][3], w[1]]),
    arr: m[m.length - 1][2],
  };
}
const polish = (f, t, w, hold = []) => {
  t = [...t];
  let p = f(t);
  for (let s = w; s > 60; s /= 2)
    for (let z = 0; z < 6; z++) {
      const was = p;
      for (let i = 0; i < t.length; i++)
        for (const d of hold.includes(i) ? [] : [-s, s]) {
          const u = [...t];
          u[i] += d;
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
        const own = i ? 0 : rec ? Math.abs(a.x[0][z] - rec.dep) : a.x[0][z];
        if (i == S.length - 1) {
          G[z] = own + (rec ? Math.abs(v - rec.arr) : 0.3 * v);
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
  for (let t = at; ; ) {
    const w = L.filter((l) => l.t[0] > t && l.t[0] <= t + WAIT);
    if (!w.length) return o;
    const x = w.find((l) => l.c <= CLEAN) || w.reduce((a, b) => (b.c < a.c ? b : a));
    o.push(x);
    t = x.t[0] + 60 * D;
  }
}
const deg = (a) => (a * 180) / Math.PI;
// ---- slingshots past planets. moon: a moon of the planet at place `at` of the list, which the ship passes on its way out
function planets(q, S, moon) {
  const first = sweep(q, S, 0, 100 * YR, null).reduce((a, b) => (b.p < a.p ? b : a));
  let r0 = first.t;
  const pass = (t, rec) => {
    if (!moon) return t;
    const m = O[moon.b];
    for (let z = 0; z < 8; z++) {
      const h = bend(q[moon.at], look(q, t).fly[moon.at - 1], rec),
        x = reachAt(h, m.a),
        T1 = 1 / (1 / m.T);
      t = [...t];
      t[moon.at] += (wrap(h.w + h.s * x.nu - ang(moon.b, t[moon.at] + x.t)) / TAU) * T1;
      t = polish((t) => price(q, t, rec), t, D / 2, [moon.at]);
    }
    return t;
  };
  r0 = pass(r0, null);
  const rec = look(q, r0),
    L = sweep(q, S, r0[0] + 100 * D, r0[0] + SPAN + 15 * YR, rec).map(({ t }) => {
      t = pass(t, rec);
      const f = look(q, t).fly;
      return { t, p: price(q, t, rec), c: Math.max(...f.map((x, i) => deg(Math.abs(wrap(x[2] - rec.fly[i][2])) / 2))) };
    });
  return { q, rec: r0, fly: rec.fly.map((f) => f.slice(0, 3)), dep: rec.dep, arr: rec.arr, L: pick(L, r0[0]), all: L };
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
// ---- three moons of Jool on the way in to a station whose height is the lowest point of the path
function moons(M) {
  const p = O.Jool,
    tau = cross("Kerbin", 100, "Jool", 3000),
    window = (z) => tau.W0 + z * tau.P;
  let b = null;
  for (let v = 1800; v <= 3600; v += 100)
    for (let r = 8e6; r <= 2.4e7; r += 1e5)
      for (const s of [1, -1]) {
        const a = p.mu / v ** 2,
          h = { e: 1 + r / a, a, b: p.mu },
          x = M.map((n) => reachAt(h, O[n].a));
        for (let t = 0; t < O.Tylo.T; t += 600) {
          const w = M.map((n, i) => ang(n, t - x[i].t) + s * x[i].nu),
            d = Math.max(...w.map((c) => Math.abs(wrap(c - w[0]))));
          if (!b || d < b.d) b = { d, t, h, r, v, s, w: w[0] };
        }
      }
  return { ...b, window, tau };
}
const TOURS = {
  "eve-duna": () => planets(["Kerbin", "Eve", "Duna"], [[80, 300, 4], [120, 480, 8]]),
  "eve-duna-jool": () => planets(["Kerbin", "Eve", "Duna", "Jool"], [[80, 300, 4], [120, 480, 8], [500, 1700, 20]], { b: "Ike", at: 2 }),
  "jool-moons": () => moons(["Tylo", "Vall", "Laythe"]),
};
if (process.argv[2]) {
  const r = TOURS[process.argv[2]]();
  if (r.all) {
    const y = (t) => (t / YR).toFixed(1);
    console.log("recorded", y(r.rec[0]), r.rec.slice(1).map((t, i) => Math.round((t - r.rec[i]) / D)), r.fly.map((f) => [f[0] | 0, f[1] | 0, Math.round(deg(f[2]))]), r.dep | 0, r.arr | 0);
    console.log("all", r.all.map((l) => `${y(l.t[0])}:${l.c.toFixed(0)}deg:${l.p | 0}`).join(" "));
    console.log("flown", r.L.map((l) => `${y(l.t[0])}: ${l.c.toFixed(1)} deg, ${l.p | 0} m/s, days ${l.t.slice(1).map((t, i) => Math.round((t - l.t[i]) / D))}`).join("\n  "));
  } else console.log(r);
}
