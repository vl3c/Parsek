// Random routes: every place is worked out again, by itself, at every launch and dock.
//   node check/random-routes.js 300 [stock|opm|x25|jnsq] [seed]
require("./rules.js")();
useSystem(process.argv[3] || "stock");

const f = (s) =>
  s < KD ? (s / 3600).toFixed(1) + "h" : s < KY ? (s / KD).toFixed(1) + "d" : (s / KY).toFixed(2) + "y";
const K = { b: "Kerbin", g: 1, lat: -0.1, lon: -74.6, stay: 1800 },
  ob_ = (b, h) => ({ b, h, stay: 1800 }),
  g = (b, lat, lon) => ({ b, g: 1, lat, lon, stay: 1800 });
global.PR = {
  a: [[K, ob_("Kerbin", 100)], 1],
  b: [[g("Mun", 5, 30), ob_("Mun", 20)], 1],
  c: [[ob_("Kerbin", 100), ob_("Mun", 20), g("Mun", 10, 20)], 1],
  d: [[K, g("Duna", 10, 40)], 0],
  e: [[ob_("Kerbin", 100), ob_("Kerbin", 250), ob_("Kerbin", 500)], 1],
  f: [[K, ob_("Kerbin", 100), g("Minmus", 0, 10)], 1],
  h: [[K, g("Kerbin", 20, 10)], 1],
  i: [[K, ob_("Kerbin", 100), ob_("Duna", 60), g("Ike", 0, 0)], 1],
};
// independent check: where every place really is when the ship leaves and docks
let seed = +(process.argv[4] || Date.now() % 1e6);
console.log(SYSTEMS[SYS] + ", seed", seed);
// mulberry32: the same routes for the same seed
const rnd = () => {
    seed = (seed + 0x6d2b79f5) | 0;
    let x = Math.imul(seed ^ (seed >>> 15), 1 | seed);
    x = (x + Math.imul(x ^ (x >>> 7), 61 | x)) ^ x;
    return ((x ^ (x >>> 14)) >>> 0) / 4294967296;
  },
  pick = (a) => a[(rnd() * a.length) | 0],
  bodies = NAMES;
let bad = 0,
  nr = 0,
  nl = 0,
  worst = 0;
// the moons at one end that have to be in place (C: innermost first) stand to the way their planet moves as in the recorded
// flight: the innermost one exactly, the next one as near as half a lap of it lets it
const stand = (m, t) => TAU * t * (1 / O[m].T - 1 / O[O[m].par].T),
  // T: the lap of a station that decides the moment before the moons do, in a loop
  // (half a lap of each one inside it, together)
  moonsOff = (C, t, t0, T = 0) =>
    C.some(({ m }, i) => Math.abs(near(stand(m, t) - stand(m, t0), TAU)) > 2e-3 + Math.abs(stand(m, 0.5 * C.slice(0, i).reduce((a, q) => a + q.T, T))));
const lap = (l, s) => (loops() || !on(l, s == l.X ? "dep" : "arr") ? (clock(l, s)[0] || { T: 0 }).T : 0);
// The windows of a route, worked out from the laps of the bodies alone: how often the two that a trip joins stand the same way to each other, and
// how often a moon at one of its ends comes by; [] for a trip that has none
const beat = (a, b) => 1 / Math.abs(1 / a - 1 / b),
  windows = (R) =>
    R.legs.map(({ X, Y }) => {
      const p = up(X.b),
        q = up(Y.b),
        anc = p.find((n) => q.includes(n)),
        ends = [[X, p], [Y, q]].map(([s, u]) => [s, u, u[u.indexOf(anc) - 1]]),
        // a station round the Sun itself stands for a planet
        [a, b] = ends.map(([s, , k]) => (k ? O[k].T : per(O[anc].mu, O[anc].R + s.h * 1e3)));
      if (X.b == Y.b || (O[anc].par && !(ends[0][2] && ends[1][2])) || Math.abs(a / b - 1) < 1e-6) return [];
      return [beat(a, b), ...ends.flatMap(([, u, k]) => (!k || u[0] == k ? [] : [beat(O[u[u.indexOf(k) - 1]].T, O[k].T)]))];
    });
const err = (w, k, e) => {
  bad++;
  if (bad < 15) console.log("BAD", w, e, k);
};
function rs() {
  const b = pick(bodies),
    gg = hasGround(b) && rnd() < 0.5;
  return gg
    ? {
        b,
        g: 1,
        lat: (rnd() * 160 - 80) | 0,
        lon: (rnd() * 360 - 180) | 0,
        stay: pick([600, 1800, 21600]),
      }
    : { b, h: rnd() < 0.5 ? O[b].lo : pick([O[b].lo, O[b].mid]), stay: pick([600, 1800, 21600]) };
}
for (let q = 0; q < +(process.argv[2] || 0); q++) {
  const n = 2 + ((rnd() * 3) | 0),
    st = [rs()];
  if (rnd() < 0.6)
    while (st.length < n)
      st.push({ ...rs(), b: pick([st[0].b, ...bodies.filter((x) => O[x].par == st[0].b || x == O[st[0].b].par)]) });
  else while (st.length < n) st.push(rs());
  for (const s of st) {
    if (s.g && !hasGround(s.b)) delete s.g;
    if (!s.g) s.h = s.h && s.h >= hmin(s.b) && s.h <= hmax(s.b) ? s.h : O[s.b].lo;
  }
  if (st.some((s, i) => i && keyOf(s) == keyOf(st[i - 1]))) continue;
  const bk = rnd() < 0.5 && keyOf(st[0]) != keyOf(st[st.length - 1]);
  if (st[0].g) st[0].wl = pick([0, 0, 1, 4]);
  for (const mode of ["route", "loop"]) {
  useReplay(mode);
  const R = build(st, bk),
    route = (mode == "loop" ? "loop: " : "") + st.map(keyOf).join(" > ") + (st[0].wl ? ` wl ${st[0].wl}` : "") + (bk ? " back" : "");
  if (!R) {
    err("nobuild", route);
    continue;
  }
  // the rules as they are, then with the loiter orbits of every stop switched at random
  const sw = () => pick([true, false, null]);
  for (const ends_ of [null, st.map(() => ({ dep: sw(), arr: sw(), via: rnd() < 0.5 }))].slice(mode == "loop" ? q % 2 : 0, mode == "loop" ? (q % 2) + 1 : 2)) {
    R.over = false;
    setEnds(R, ends_ || st.map(() => ({})));
    const t0 = Date.now(),
      A = runsNew(R, 5),
      name = route + (ends_ ? " ends " + JSON.stringify(ends_) : "");
    if (Date.now() - t0 > 1500) console.log("slow", Date.now() - t0, name);
    nr++;
    if (A.length < 5) err("few", name, A.length);
    const W = windows(R),
      wide = Math.max(0, ...W.flat());
    A.forEach((r, i) => {
      // two ships that come home together: no launch of its own for the second
      if (i && r.end - A[i - 1].end < 60) err("together", name, i);
      if (i) {
        // A route has one ship under way, unless it goes to another planet and takes longer than the time between two windows: then one leaves at every window, or at
        // every nth with 20 ships under way. Looked at for one trip between two planets: a moon at an
        // end, or a trip before it, makes some ships be there sooner than one that left a window earlier, which is then left out.
        const p = A[i - 1],
          gap = r.L - p.L;
        if (mode == "route" && r.L < p.end - 1 && !(R.legs.some((l) => l.c && l.c.anc == "Sun") && p.end - p.L > wide && wide)) err("overlap", name, [i, (p.end - p.L) / KY, wide / KY]);
        if (mode == "route" && R.legs.length == 1 && R.P.every((q) => O[q.b].par == "Sun") && wide && p.end - p.L > 1.5 * wide && gap > (R.nth + 2.1) * wide) err("window left out", name, [i, gap / wide, R.nth]);
        // one launch for each rare window, for a loop too
        W.forEach(([w], j) => {
          const G = (q) => q.o.find((z) => z.l.i == j).G;
          if (w > 20 * KY && G(r) - G(p) < Math.min(w / 2, 30 * KY) - 1) err("the same rare window again", name, (G(r) - G(p)) / KY);
        });
      }
      // the latest start: a ship that leaves a little or much later is there later, or needs more fuel. (The page finds
      // the last start to within one lap of the first stop.)
      const x = (q) => q.o.reduce((a, z) => a + z.x, 0);
      for (const s of [30, 600, 7200, 5 * KD]) {
        const q = r.L + s < r.end && runNew(R.best || R, r.L + s, r.from);
        // the best path of 30 years depends on when those years begin, so a later start can be the better one there
        if (q && ![r, q].some((e) => e.o.some((z) => z.rare)) && q.end < r.end + 0.5 && x(q) < x(r) + 0.01 && q.L > r.L + r.o[0].l.Y.o.T) err("starts too early", name, s);
      }
      let pd = -1;
      r.o.forEach((z) => {
        nl++;
        const l = z.l,
          X = l.X,
          Y = l.Y,
          w = (o, t) => R.ang(o, t);
        if (z.L < pd - 1.5) err("early", name, z.L - pd);
        if (z.G < z.L + (l.kind == "hop" ? 0 : X.up) - 1 || z.E < z.G || z.dock < z.E) err("order", name, l.kind);
        // a switched off orbit is not flown
        if (l.kind != "hop" && X.o.no && !z.need && !on(l, "dep") && z.G - z.L - X.up > 2) err("dep", name, z.G - z.L - X.up);
        if (l.kind != "hop" && Y.o.no && !z.need && !on(l, "arr") && z.dock - Y.dn - z.E > 2) err("arr", name, z.dock - Y.dn - z.E);
        if (l.kind == "same") {
          const da = near(
            z.at2
              ? near(z.at2(z.dock - Y.dn) + Y.sd - w(Y.o, z.dock), TAU) + near(z.at2(z.E) - w(X.o, z.L) - Math.PI, TAU)
              : (z.at ? z.at(z.G) : w(X.o, z.L) + X.sw) + Math.PI + Y.sd - w(Y.o, z.dock),
            TAU,
          );
          worst = Math.max(worst, Math.abs(da) * Y.o.r);
          if (Math.abs(da) > 2e-3) err("place", name, da);
          if (!z.at && Math.abs(z.n * (z.Tp || 0) - (z.G - z.L - X.up)) > 2) err("laps", name, z.n * z.Tp - (z.G - z.L - X.up));
          if (z.x > l.c.max + 0.01) err("fuel", name, z.x);
        }
        // a landing from a level orbit: within one lap, over the landing place
        const lev = l.kind == "cross" && z.at2;
        if (lev) {
          if (z.dock - Y.dn - z.E > 1.1 * z.Tb * (1 / (1 - z.Tb / Y.o.T))) err("lap", name, z.dock - Y.dn - z.E);
          const da = near(z.at2(z.dock - Y.dn) + Y.sd - w(Y.o, z.dock), TAU);
          if (Math.abs(da) > 2e-3) err("land", name, da);
        } else if (l.kind == "cross" && Y.g && !faces(l, Y) && z.dock - Y.dn - z.E > 2) err("level", name, z.dock - Y.dn - z.E);
        if (l.kind == "cross") {
          const c = l.c;
          if (l.G0 && moonsOff(c.C1, z.G, l.G0, lap(l, X))) err("moon it leaves", name, 1);
          if (l.E0 && moonsOff(c.C2, z.E, l.E0, lap(l, Y))) err("moon it reaches", name, 1);
          // The side of the body on which the ship leaves it, and comes to the next one, is the same at every launch, seen from the way that
          // body moves (for a trip between a planet and its moon: from the moon). An aimed path goes round the planet a little more
          // or less than half, so there only the end at the moon is fixed.
          const moves = (s) => (TAU / O[s.b == c.anc ? c.k1 || c.k2 : s.b].T),
            side = (s, t, a, t0, a0) => Math.abs(near(a - a0 - moves(s) * (t - t0), TAU)) > 2e-3,
            some = (s) => s.o.no && O[s.b].par && !faces(l, s) && !(c.turn ? 0 : z.aim && s.b == c.anc),
            leaves = z.at ? z.at(z.G) : w(X.o, z.L) + X.sw,
            comes = z.at2 ? z.at2(z.E) : w(Y.o, z.dock) - Y.sd;
          if (some(X) && z.out == null && side(X, z.G, leaves, l.G0, w(X.o, l.s0) + X.sw)) err("side it leaves on", name, z.G);
          if (z.out != null && !(Math.abs(z.out) <= 90 + 1e-6)) err("corner on the way out", name, z.out);
          if (some(Y) && !z.bend && side(Y, z.E, comes, l.E0, w(Y.o, l.e0) - Y.sd)) err("side it comes to", name, z.E);
          if (z.at && !z.aim && X.g && z.G - z.L - X.up > 1.01 / (1 / z.Tp - 1 / X.o.T)) err("low laps", name, z.G - z.L);
          if (!c.turn) {
            // the path round the planet reaches the moon where it is then, on the far side from the start
            const m = O[c.k1 || c.k2],
              moon = (t) => m.l0 + (TAU * t) / m.T,
              da = c.k2 ? leaves + Math.PI - moon(z.E) : comes - moon(z.G) - Math.PI;
            if ((c.k2 ? X : Y).o.no && Math.abs(near(da, TAU)) > (z.aim ? (mode == "loop" ? 1.2 : 0.7) : 2e-3)) err("far", name, near(da, TAU));
          }
          if (z.n && !z.at && Math.abs(z.n * z.Tp - (z.G - z.L - X.up)) > 2) err("laps1", name, 1);
          if (z.nb && !lev && Math.abs(z.nb * z.Tb - (z.dock - Y.dn - z.E)) > 2) err("laps2", name, 1);
          // round one planet: 2%
          if (mode == "route" && !c.turn && !tilt(l) && !c.m1 && !c.m2 && z.x > c.max + 0.01) err("fuel", name, z.x);
        }
        // a loop never circles beside a station, and stays one lap of it
        if (mode == "loop" && l.kind != "hop" && ((!X.g && X.o.no && z.G - z.L > 1) || (!Y.g && Y.o.no && z.dock - z.E > 1))) err("circles in a loop", name, [z.G - z.L, z.dock - z.E]);
        pd = z.dock + (Y.o.no ? stay(Y) : 0);
      });
      const s = r.ph.reduce((a, p) => a + p.b - p.a, 0);
      if (Math.abs(s - (r.end - r.L)) > 5) err("phases", name, s - (r.end - r.L));
    });
  }
  if (mode == "loop") continue;
  const B = runsOld(R, 5);
  B.forEach((r) => {
    for (const z of r.o) if (!(z.dock >= z.L)) err("old", route, 1);
  });
  }
}
useReplay("route");
// today's game from one station by the ground to another round the same body, straight up or by a low orbit, and down again or not: both
// stations and the ground stand to the flown path as they have to, and no ship waits where the next pass of the first one would bring it as soon
for (const [b, a, z] of [["Kerbin", 100, 600], ["Mun", 20, 200], ["Mun", 300, 100], ["Minmus", 25, 60], ["Duna", 100, 300]])
  for (const dep of [false, true])
    for (const more of [[], [g(b, 20, 80)]]) {
      const S = [ob_(b, a), { ...g(b, 5, 30), dep }, ob_(b, z), ...more],
        R = build(S, false),
        name = `today ${b} ${a} ${z} ${dep} ${more.length}`;
      setEnds(R, S);
      const B = runsOld(R, 6),
        pass = oldByGround(R);
      if (!pass || B.length != 6) err("by the ground", name, pass);
      B.forEach((r, i) => {
        if (i && r.L < B[i - 1].end - 1) err("overlap", name, i);
        for (const q of r.o) {
          const { X, Y } = q.l,
            da = near((q.at ? q.at(q.G) : R.ang(X.o, q.L) + X.sw) + Math.PI + Y.sd - R.ang(Y.o, q.dock), TAU);
          if (!q.at2 && Math.abs(da) > 2e-3) err("place", name, da);
        }
        const [p, q] = r.o;
        if (Math.abs(near(p.L - p.l.s0, pass)) > 1) err("off the pass", name, p.L);
        // a wait longer than that is right only when a launch from the next pass gets there later
        if (q.G - q.l.X.up - p.dock - q.l.X.stay > pass) {
          const n = fly(p.l, p.L + pass / 2, false),
            m = n && fly(q.l, n.dock + (q.l.X.stay || 0));
          if (m && m.dock <= q.dock + 1) err("waits too long", name, q.G - p.dock);
        }
        if (dep ? q.L - p.dock - q.l.X.stay > 1 : q.G - q.L - q.l.X.up > 1) err("waits at the wrong place", name, q.L - p.dock);
      });
    }
console.log("random", nr, "route runs,", nl, "legs, bad", bad, "worst m", worst.toFixed(3));
if (SYS == "stock") for (const k in PR) {
  const R = build(...PR[k]);
  const t0 = Date.now(),
    A = runsNew(R),
    t1 = Date.now(),
    B = runsOld(R);
  console.log(
    k,
    "new",
    A.length,
    A.length > 1 ? f((A[A.length - 1].end - A[0].end) / (A.length - 1)) : "",
    t1 - t0,
    "ms; old",
    B.length,
    B.length > 1 ? f((B[B.length - 1].end - B[0].end) / (B.length - 1)) : "",
    Date.now() - t1,
  );
  console.log("  ", A[1] && A[1].ph.map((p) => p.k + " " + f(p.b - p.a)).join(", "));
  console.log(
    "  old",
    B[1] && B[1].ph.map((p) => p.k + " " + f(p.b - p.a)).join(", "),
    B[1] && B[1].o.map((r) => (r.miss ? ((r.miss / 1e3) | 0) + "km" : "ok")).join(),
  );
}
process.exit(bad ? 1 : 0);
