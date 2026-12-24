// Random routes: every place is worked out again, by itself, at every launch and dock.
//   node check/random-routes.js 300 [stock|opm] [seed]
eval(require("./rules.js")());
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
  moonsOff = (C, t, t0) => C.some(({ m }, i) => Math.abs(near(stand(m, t) - stand(m, t0), TAU)) > 2e-3 + (i ? Math.abs(stand(m, 0.5 * C[i - 1].T)) : 0));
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
  const R = build(st, bk),
    route = st.map(keyOf).join(" > ") + (st[0].wl ? ` wl ${st[0].wl}` : "") + (bk ? " back" : "");
  if (!R) {
    console.log("nobuild", route);
    continue;
  }
  // the rules as they are, then with the loiter orbits of every stop switched at random
  const sw = () => pick([true, false, null]);
  for (const ends_ of [null, st.map(() => ({ dep: sw(), arr: sw(), via: rnd() < 0.5 }))]) {
    R.over = false;
    setEnds(R, ends_ || st.map(() => ({})));
    const t0 = Date.now(),
      A = runsNew(R, 5),
      name = route + (ends_ ? " ends " + JSON.stringify(ends_) : "");
    if (Date.now() - t0 > 1500) console.log("slow", Date.now() - t0, name);
    nr++;
    if (A.length < 5) console.log("few", A.length, name);
    A.forEach((r, i) => {
      // two ships that come home together: no launch of its own for the second
      if (i && r.end - A[i - 1].end < 60) err("together", name, i);
      if (i && !R.over && r.L < A[i - 1].end - 1) err("overlap", name, i);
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
        if (l.kind != "hop" && l.G0 && !z.need && !on(l, "dep") && z.G - z.L - X.up > 2) err("dep", name, z.G - z.L - X.up);
        if (l.kind != "hop" && l.G0 && !z.need && !on(l, "arr") && z.dock - Y.dn - z.E > 2) err("arr", name, z.dock - Y.dn - z.E);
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
          const c = l.c,
            s2 = near(z.dock - l.e0, Y.o.T);
          if (l.G0 && moonsOff(c.C1, z.G, l.G0)) err("moon it leaves", name, 1);
          if (l.E0 && moonsOff(c.C2, z.E, l.E0)) err("moon it reaches", name, 1);
          if (!c.turn && (z.at || z.aim || deep(l))) {
            // up: the ship is on the far side of the planet from where the moon will be, and the station is where it docks. down:
            // it leaves the moon on the side it left it in the flight. An aimed path goes round a little more or less than half.
            const m = O[c.k1 || c.k2],
              moon = (t) => m.l0 + (TAU * t) / m.T,
              g1 = z.at ? z.at(z.G) : w(X.o, z.L) + X.sw,
              half = z.aim ? 0.7 : 2e-3,
              da = c.k2 ? near(g1 + Math.PI - moon(z.E), TAU) : l.G0 && !faces(l, X) ? near(g1 - moon(z.G) - w(X.o, l.s0) - X.sw + moon(l.G0), TAU) : 0;
            if (Math.abs(da) > (c.k2 ? half : 2e-3)) err("far", name, da);
            if (z.at && !z.aim && z.G - z.L - X.up > 1.01 / (1 / z.Tp - 1 / m.T)) err("tilt", name, z.G - z.L);
            if (c.k1 && !lev && Math.abs(near(w(Y.o, z.dock) - Y.sd - moon(z.G) - Math.PI, TAU)) > half) err("home", name, 1);
            if (c.k2 && l.G0 && !lev && !faces(l, Y)) {
              const s = near(z.dock - l.e0 - ((TAU / Y.o.w) * (z.aim ? z.E - l.E0 : z.G - l.G0)) / m.T, Y.o.T);
              if (Math.abs(s) > 2) err("tend", name, s);
            }
          } else if (!X.o.no || !Y.o.no) {
            // half of a trip by a low orbit round the planet
            const q1 = near(z.L - l.s0 - (z.aim ? ((TAU / X.o.w) * (z.G - l.G0)) / O[X.b].T : 0), X.o.T);
            if (Math.abs(q1) > 2 && !faces(l, X)) err("via", name, q1);
          } else if (!turns(l) && !tilts(l)) {
            // a trip that leaves or arrives without an orbit: the place stands to the side the ship leaves or comes from as in the
            // flight, and that side turns with the planet. With an orbit: it is back at its recorded angle.
            const turned_ = (t, b, r) => (z.aim || z.bend ? ((TAU / r.w) * t) / O[b].T : 0),
              q1 = near(z.L - l.s0 - (!on(l, "dep") ? turned_(z.G - l.G0, X.b, X.o) : 0), X.o.T),
              q2 = near(z.dock - l.e0 - (!on(l, "arr") ? turned_(z.E - l.E0, Y.b, Y.o) : 0) - ((z.bend || 0) / 360) * (TAU / Y.o.w), Y.o.T);
            if (!faces(l, X) && Math.abs(near(z.L - l.s0, X.o.T)) > 2 && Math.abs(q1) > 2) err("start", name, q1);
            if (z.bend && !Y.g) err("bend", name, z.bend);
            if (!lev && !faces(l, Y) && Math.abs(s2) > 2 && Math.abs(q2) > 2) err("end", name, q2);
            if (!c.turn && Math.abs(near(z.G - c.W0, c.P)) > 2) err("moon", name, 1);
          } else {
            const sp = (TAU * (z.L - l.s0)) / O[c.k1 || c.k2].T;
            if (
              Math.abs(near((z.L - l.s0) * X.o.w - sp, TAU)) > 2e-3 &&
              Math.abs(X.o.T / O[c.k1 || c.k2].T - 1) > 1e-5
            )
              err("tstart", name, 1);
            if (!lev && !faces(l, Y) && Math.abs(near((z.dock - l.e0) * Y.o.w - sp, TAU)) > 2e-3)
              err("tend", name, near((z.dock - l.e0) * Y.o.w - sp, TAU));
          }
          if (z.n && !z.at && Math.abs(z.n * z.Tp - (z.G - z.L - X.up)) > 2) err("laps1", name, 1);
          if (z.nb && !lev && Math.abs(z.nb * z.Tb - (z.dock - Y.dn - z.E)) > 2) err("laps2", name, 1);
          // round one planet: 2%, or what a path aimed between two of its moons may cost (AIM)
          if (O[c.anc].par && !tilt(l) && !c.m1 && !c.m2 && z.x > (c.turn ? AIM : c.max) + 0.01) err("fuel", name, z.x);
        }
        pd = z.dock + (Y.stay || 0);
      });
      const s = r.ph.reduce((a, p) => a + p.b - p.a, 0);
      if (Math.abs(s - (r.end - r.L)) > 5) err("phases", name, s - (r.end - r.L));
    });
  }
  const B = runsOld(R, 5);
  B.forEach((r) => {
    for (const z of r.o) if (!(z.dock >= z.L)) err("old", route, 1);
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
