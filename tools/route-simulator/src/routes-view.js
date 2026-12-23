// ---- whole routes: the page part
const E = (i) => document.getElementById(i),
  MO = [
    ["plan", "Ideal"],
    ["old", "Today's game"],
  ];
let ST = [],
  BK = false,
  mo = "plan",
  R,
  RU = {},
  T = 0,
  END = 1,
  T0 = 0,
  go = false,
  lt = 0,
  vw = "auto",
  DR = null;
const sc = (i) => (i < 5 ? `var(--s${i + 1})` : "var(--soft)"),
  K = () => RU[mo] || [],
  nl = (s) =>
    s.g
      ? `${s.b == "Kerbin" && Math.abs(s.lat + 0.1) < 0.3 && Math.abs(s.lon + 74.6) < 0.6 ? "Kerbin, Space Center" : The(s.b) + ", ground"}`
      : `${The(s.b)}, ${km(s.h)}`;
const nm = (p) => (p.own ? "the mother ship" : p.o.no ? "stop " + p.o.no : "a low orbit round " + the(p.b)),
  KSC = { b: "Kerbin", g: 1, lat: -0.1, lon: -74.6 },
  OR = (b, h, stay = 10) => ({ b, h, stay, lat: 0, lon: 0 }),
  GD = (b, lat, lon, stay = 10) => ({ b, g: 1, lat, lon, h: O[b].lo, stay });
const ksc = () => ({ ...KSC, h: 100, stay: 10 }),
  KS = (h = 150) => OR("Kerbin", h),
  MS = () => OR("Mun", 20),
  MB = () => GD("Mun", 10, 20),
  NS = () => OR("Minmus", 20),
  NB = () => GD("Minmus", 0, 10),
  DS = () => OR("Duna", 60),
  DB = () => GD("Duna", 10, 40),
  // The numbers are how the owner names a route when he gives feedback: a new one goes to the end of the last group.
  EXR = [
    ["From the Space Center (KSC)"],
    ["KSC to Kerbin station", () => [ksc(), KS()]],
    ["KSC to Kerbin base", () => [ksc(), GD("Kerbin", 20, 10)]],
    ["KSC to Mun station", () => [ksc(), MS()]],
    ["KSC to Mun base", () => [ksc(), MB()]],
    ["KSC to Minmus station", () => [ksc(), NS()]],
    ["KSC to Minmus base", () => [ksc(), NB()]],
    ["KSC to Duna station", () => [ksc(), DS()]],
    ["KSC to Duna base", () => [ksc(), DB()]],
    ["KSC to Ike station", () => [ksc(), OR("Ike", 20)]],
    ["From a Kerbin station at 150 km"],
    ["Kerbin station to a higher station", () => [KS(), KS(500)]],
    ["Kerbin station to a lower station", () => [KS(), KS(100)]],
    ["Kerbin station to KSC", () => [KS(), ksc()]],
    ["Kerbin station to Mun station", () => [KS(), MS()]],
    ["Kerbin station to Mun base", () => [KS(), MB()]],
    ["Kerbin station to Minmus station", () => [KS(), NS()]],
    ["Kerbin station to Minmus base", () => [KS(), NB()]],
    ["Kerbin station to Duna station", () => [KS(), DS()]],
    ["Kerbin station to Duna base", () => [KS(), DB()]],
    ["From other places"],
    ["Mun base to Mun station", () => [MB(), MS()]],
    ["Mun station to Mun base", () => [MS(), MB()]],
    ["Mun station to Kerbin station", () => [MS(), KS()]],
    ["Mun station to Minmus station", () => [MS(), NS()]],
    ["Minmus base to Kerbin station", () => [NB(), KS()]],
    ["Minmus station to Duna station", () => [NS(), DS()]],
    ["Laythe base to Vall station", () => [GD("Laythe", 5, 60), OR("Vall", 20)]],
    ["With stops on the way"],
    ["KSC, Kerbin station, higher station", () => [ksc(), KS(), KS(500)]],
    ["Three Kerbin stations", () => [KS(), KS(250), KS(500)]],
    ["KSC, Kerbin station, Mun station", () => [ksc(), KS(), MS()]],
    ["KSC, Mun station, Mun base", () => [ksc(), MS(), MB()]],
    ["KSC, Minmus station, Minmus base", () => [ksc(), NS(), NB()]],
    ["KSC, Kerbin station, Mun station, Mun base", () => [ksc(), KS(), MS(), MB()]],
    ["KSC, Duna station, Duna base", () => [ksc(), DS(), DB()]],
    ["KSC, Kerbin station, Duna station, Duna base", () => [ksc(), KS(), DS(), DB()]],
    ["KSC, Kerbin station, Duna station, Ike base", () => [ksc(), KS(), DS(), GD("Ike", 0, 0)]],
    ["Cases without a rule until now"],
    ["Mun station to Ike station", () => [MS(), OR("Ike", 20)]],
    ["KSC to a station round the Sun", () => [ksc(), { b: DOT, g: 1, lat: 0, lon: 0, h: 0, stay: 10 }]],
    [
      "KSC, Mun base and back, with a mother ship round the Mun",
      () => [ksc(), { ...MS(), own: 1 }, MB(), { ...MS(), own: 1 }, ksc()],
    ],
    ["KSC past Tylo to Jool station", () => [ksc(), { ...OR("Jool", 3000), past: "Tylo" }]],
    ["Slingshots and rare windows"],
    ["KSC past Eve to Duna station", () => [ksc(), { ...DS(), tour: "eve-duna" }]],
    ["KSC past Eve, Duna and Ike to Jool station", () => [ksc(), { ...OR("Jool", 3000), tour: "eve-duna-jool" }]],
    ["KSC past Vall and Laythe to Tylo station", () => [ksc(), { ...OR("Tylo", 50), tour: "jool-moons" }]],
    ["KSC, Jool station, Eeloo station", () => [ksc(), OR("Jool", 3000), OR("Eeloo", 50)]],
    ["KSC to Moho base", () => [ksc(), GD("Moho", 5, 40)]],
    ["Minmus station to Bop station", () => [NS(), OR("Bop", 30)]],
  ];
// examples that today's game view does not work out
const only = () => R.P.some((p) => p.own || p.past || p.tour || p.b == DOT);
// ---- why a wait happens
const inPlace = (l) => {
    const c = l.c;
    if (l.kind != "cross") return `${nm(l.Y)} is in place`;
    return c.turn
      ? `${c.k1 ? The(c.k1) : cap(nm(l.X))} and ${c.k2 ? the(c.k2) : nm(l.Y)} are in the right position to each other`
      : mo == "plan" && (turns(l) || tilts(l))
        ? `${cap(nm(c.k1 ? l.Y : l.X))} and ${the(c.k1 || c.k2)} fit together`
        : `${the(c.k1 || c.k2)} is back at its recorded place`;
  },
  list = (a) => a.slice(0, -1).join(", ") + " and " + a[a.length - 1],
  cap = (s) => s[0].toUpperCase() + s.slice(1),
  low = (s) => (/^(The|Stop|A) /.test(s) ? s[0].toLowerCase() + s.slice(1) : s);
function why2(p) {
  const r = p.r,
    l = r.l,
    X = l.X,
    Y = l.Y;
  if (p.k == "load") return X.own ? "the lander and the mother ship are together" : "the planned stop";
  if (p.k == "past") return `on the recorded path, turned to fit`;
  if (p.k == "in" && r.way) return `past ${list(l.tour.M.slice(1))} on the way, all in place again`;
  if (p.k == "in") return `aimed so that ${the(l.Y.b)} is in place`;
  if (p.k == "trip" && l.from) return "without a stop there";
  if (p.k == "wait" && X.own) return `until ${Y.g ? `the way to ${nm(Y)} is right` : low(inPlace(l))}`;
  if (p.k == "circ" && r.at)
    return `until ${l.kind == "same" ? nm(Y) : l.c.k2 ? the(l.c.k2) : `the way to ${the(Y.b)} is right`}${l.kind == "same" || l.c.k2 ? " is in the right position" : ""}`;
  if (p.k == "circ")
    return l.w && mo == "old"
      ? oldTurned(R) ? "as recorded" : "your recorded laps, more or fewer of them so that " + nm(Y) + " is in place"
      : l.kind == "same" ? `until ${nm(Y)} is in place` : mo == "old" ? "as recorded" : `until ${low(inPlace(l))}`;
  if (p.k == "circ2")
    return r.hold
      ? `today the ship is held far out until ${l.c.m2 ? the(l.c.m2) + " is back at its recorded place" : Y.g ? "the landing site is under it" : nm(Y) + " comes round"}`
      : Y.g && locked(Y.b)
        ? "once round before the landing"
      : Y.g
        ? r.at2 ? "until the landing site is under the ship" : "until the landing site has turned under the ship"
        : `until ${nm(Y)} comes round`;
  if (p.k == "wait")
    return mo == "old"
      ? "the game times the next flight here, or it is as recorded"
      : l.kind == "cross"
        ? `until ${low(inPlace(l))}`
        : l.kind == "same"
          ? mo == "plan" && turns(l)
            ? `until ${nm(X)} and ${nm(Y)} are the right distance apart`
            : `until ${nm(X)} and ${nm(Y)} are close enough to meet for circling to do the rest`
          : "";
  if (p.k == "trip") {
    const e = Math.max(r.x, 0);
    if (mo == "plan" && tilt(l)) return `with a change of plane on the way, for ${nf(e, e < 10 ? 1 : 0)} m/s${r.aim ? ", aimed so that both ends are in place" : ""}`;
    return [r.aim ? "on a path aimed so that both ends are in place" : "", e >= 0.05 ? `${nf(e, e < 10 ? 1 : 0)} m/s extra fuel in all` : ""]
      .filter(Boolean)
      .join(", ");
  }
  return "";
}
function what(p) {
  const l = p.r.l,
    X = l.X,
    Y = l.Y,
    r = p.r;
  if (p.k == "in" && r.way) return `Flies round Jool to ${the(Y.b)}`;
  if (p.k == "in") return `Falls towards ${the(l.c.k2)} and passes ${the(Y.b)}`;
  if (p.k == "trip" && l.tour) return `Flies ${l.from ? "on " : ""}from ${the(X.b)} to ${the(l.c.k2)}`;
  if (p.k == "trip" && l.from) return `Flies on from ${the(l.from)} to a low orbit round ${the(Y.b)}`;
  if (p.k == "past") return `Passes ${the(Y.b)}`;
  if (p.k == "trip" && l.in) return `Flies from ${the(X.b)} to ${the(l.c.k2)}`;
  return {
    load: X.own ? "Docked at the mother ship" : `${X.g ? "On the ground" : "Docked"} at ${nm(X)}, loading and unloading`,
    wait: `${X.g ? "Waits on the ground" : "Waits docked"} at ${nm(X)}`,
    up: `Takes off from ${nm(X)}`,
    circ: r.at ? `Circles ${the(X.b)}` : `Circles ${the(X.b)}, ${r.n} lap${r.n > 1 ? "s" : ""} of ${dur(r.Tp)}`,
    trip:
      l.kind == "hop"
        ? `Flies to ${nm(Y)}`
        : `Flies ${l.kind == "cross" ? `from ${the(X.b)} to ${the(Y.b)}` : `up or down to ${nm(Y)}`.replace("up or down", Y.o.r > X.o.r * 1.0001 ? "up" : Y.o.r < X.o.r * 0.9999 ? "down" : "across")}`,
    circ2: r.at2
      ? `Circles ${the(Y.b)}`
      : r.hold
      ? `Waits far out from ${the(Y.b)}`
      : `Circles ${the(Y.b)}, ${r.nb} lap${r.nb > 1 ? "s" : ""} of ${dur(r.Tb)}`,
    down: `Lands at ${nm(Y)}`,
  }[p.k];
}
// ---- where things are
const bang = (k, u) => O[k].l0 + (TAU * u) / O[k].T,
  pol = (r, a) => [r * Math.cos(a), r * Math.sin(a)],
  rotv = (p, a) => [p[0] * Math.cos(a) - p[1] * Math.sin(a), p[0] * Math.sin(a) + p[1] * Math.cos(a)];
const grd = (s) => O[s.b].R * Math.cos(s.lat * RAD),
  spot = (o, u) => pol(o.g ? O[o.b].R * Math.cos(o.lat * RAD) : o.r, R.ang(o, u));
const frameOf = (p) =>
  p.k == "in" || p.k == "past" ? p.r.l.c.k2 :
  p.k == "trip"
    ? p.r.l.kind == "cross"
      ? p.r.l.c.anc
      : p.r.l.X.b
    : p.k == "circ2" || p.k == "down"
      ? p.r.l.Y.b
      : p.r.l.X.b;
const otherEnd = (p) => {
  const r = p.r,
    b = p.k == "circ" ? r.l.X : r.l.Y,
    T = p.k == "circ" ? r.Tp : r.Tb;
  return 2 * Math.cbrt(O[b.b].mu * (T / TAU) ** 2) - b.o.r;
};
function ship(p, u) {
  const r = p.r,
    l = r.l,
    X = l.X,
    Y = l.Y,
    f = Math.min(1, Math.max(0, (u - p.a) / (p.b - p.a)));
  if (p.k == "past" || r.way && p.k == "in") return onPass(r.near || r.way, u - (r.way ? r.way.at : r.E));
  if (p.k == "trip" && r.path) return r.path(u);
  if (p.k == "in") return comesIn(l.in, p.b - u, bang(Y.b, p.b), O[l.c.k2].mu);
  if (p.k == "load" || p.k == "wait") return spot(X.o, u);
  if (p.k == "up") {
    const q = Math.sin((f * Math.PI) / 2);
    return pol(grd(X) + (X.o.r - grd(X)) * q, R.ang(X.o, p.a) + X.sw * f * f);
  }
  if (p.k == "down") {
    const g = 1 - f,
      q = Math.sin((g * Math.PI) / 2);
    return pol(grd(Y) + (Y.o.r - grd(Y)) * q, R.ang(Y.o, p.b) - Y.sd * g * g);
  }
  if (p.k == "circ" && r.at) return pol(X.o.r, r.at(u));
  if (p.k == "circ") return rotv(pos(O[X.b].mu, X.o.r, otherEnd(p), u - p.a), R.ang(X.o, r.L) + X.sw);
  if (p.k == "circ2" && r.at2) return pol(Y.o.r, r.at2(u));
  if (p.k == "circ2")
    return r.hold ? null : rotv(pos(O[Y.b].mu, Y.o.r, otherEnd(p), u - p.a), R.ang(Y.o, r.dock) - Y.sd);
  if (l.kind == "hop") {
    const v = (s) => [
        Math.cos(s.lat * RAD) * Math.cos(s.lon * RAD),
        Math.cos(s.lat * RAD) * Math.sin(s.lon * RAD),
        Math.sin(s.lat * RAD),
      ],
      a = v(X),
      b = v(Y),
      w = l.arc || 1e-6,
      s = Math.sin(w) || 1e-6,
      m = Math.sin((1 - f) * w) / s,
      n = Math.sin(f * w) / s,
      h = 1 + 4 * f * (1 - f) * Math.min(0.35, 0.08 + w * 0.12);
    return rotv([(m * a[0] + n * b[0]) * h * O[X.b].R, (m * a[1] + n * b[1]) * h * O[X.b].R], (TAU * u) / X.o.T);
  }
  if (l.kind == "same")
    return rotv(pos(O[X.b].mu, X.o.r, Y.o.r, f * l.c.tau), r.at ? r.at(r.G) : R.ang(X.o, r.L) + X.sw);
  const c = l.c,
    off = mo == "old" && r.miss >= 1e9,
    Gt = off ? l.G0 : r.G,
    Et = off ? l.E0 : r.E,
    g1 = c.k1 ? bang(c.k1, Gt) : r.at ? r.at(Gt) : R.ang(X.o, off ? l.s0 : r.L) + X.sw,
    g2 = c.k2 ? bang(c.k2, Et) : R.ang(Y.o, off ? l.e0 : r.dock) - Y.sd,
    sw = c.turn || r.aim ? mod(g2 - g1, TAU) : Math.PI;
  const e = Math.abs(c.r1 - c.r2) / (c.r1 + c.r2),
    out = c.r1 < c.r2,
    Ek = kep(Math.PI * f + (out ? 0 : Math.PI), e),
    nu = 2 * Math.atan2(Math.sqrt(1 + e) * Math.sin(Ek / 2), Math.sqrt(1 - e) * Math.cos(Ek / 2)),
    w = f >= 1 ? Math.PI : mod(nu - (out ? 0 : Math.PI), TAU) || 0;
  return pol(((c.r1 + c.r2) / 2) * (1 - e * Math.cos(Ek)), g1 + (w * sw) / Math.PI);
}
// moments of a trip that lie evenly along its path
const even = (p, j) => {
  const l = p.r.l,
    c = l.c;
  if (p.k != "trip" || !c) return j;
  const a = l.kind == "cross" ? c.r1 : l.X.o.r,
    b = l.kind == "cross" ? c.r2 : l.Y.o.r,
    e = Math.abs(a - b) / (a + b),
    g = (x) => x - (e * Math.sin(Math.PI * x)) / Math.PI;
  return a < b ? g(j) : 1 - g(1 - j);
};
const inside = (b, f) => {
    for (; b; b = O[b].par) if (O[b].par == f) return b;
    return null;
  },
  run = () => {
    const q = K();
    let i = q.findIndex((r) => T <= r.end);
    if (i < 0) i = q.length - 1;
    return i;
  },
  phase = (r, u) => r.ph.find((p) => u <= p.b) || r.ph[r.ph.length - 1];
// ---- the drawing
const bodiesIn = () => {
  const s = new Set();
  R.P.forEach((p) => s.add(p.b));
  R.legs.forEach((l) => l.kind == "cross" && s.add(l.c.anc) && [l.c.k1, l.c.k2].forEach((k) => k && s.add(k)));
  R.P.forEach((p) => p.past && s.add(p.past));
  R.legs.forEach((l) => l.tour && [...l.tour.q, ...(l.tour.M || []), ...(l.tour.q.includes("Duna") && l.tour.q.length > 3 ? ["Ike"] : [])].forEach((b) => s.add(b)));
  return [...NAMES, DOT].filter((n) => s.has(n));
};
function draw() {
  const q = K(),
    id = "rorb";
  if (!q.length) {
    E(id).innerHTML = '<text x="280" y="250" text-anchor="middle">No launch found</text>';
    return;
  }
  const i = run(),
    r = q[i],
    p = T < r.L ? null : phase(r, T),
    p1 = p || r.ph[0],
    b = vw == "auto" ? frameOf(p1) : vw,
    l = p1.r.l,
    W = 560,
    H = 520;
  // what has to fit
  let m = O[b].R;
  const auto = vw == "auto";
  if (auto) {
    m = reach(p1, r);
  } else {
    R.ob.forEach((o) => {
      if (o.b == b) m = Math.max(m, o.r);
    });
    bodiesIn().forEach((n) => {
      if (O[n].par == b) m = Math.max(m, O[n].a);
    });
  }
  const k = (H / 2 - 34) / m,
    cx = W / 2,
    cy = H / 2,
    pr = (v) => [cx + k * v[0], cy - k * v[1]],
    far = 290 / k;
  let s = `<text x="4" y="18" class="hd">Around ${the(b)}</text><circle cx="${cx}" cy="${cy}" r="${Math.max(b == "Sun" ? 6 : 4, k * O[b].R)}" fill="${COL[b]}"/>`,
    top = "";
  const D = (pts) =>
    pts
      .map((v, j) => {
        const z = pr(v);
        return (j ? "L" : "M") + z[0].toFixed(1) + " " + z[1].toFixed(1);
      })
      .join("");
  const mark = (v, cl, t, rr, dy) => {
    const z = pr(v);
    if (Math.hypot(z[0] - cx, z[1] - cy) > 300) return "";
    return `<g transform="translate(${z[0].toFixed(1)} ${z[1].toFixed(1)})"><circle r="${rr}" fill="${cl}" stroke="var(--bg)" stroke-width="2"/><text y="${dy}" text-anchor="middle" class="tg">${t}</text></g>`;
  };
  for (const n of bodiesIn())
    if (O[n].par == b && O[n].a < far * 1.02) {
      s += `<circle cx="${cx}" cy="${cy}" r="${k * O[n].a}" fill="none" stroke="var(--soft)" stroke-width="1.3" opacity=".7"/>`;
      top += mark(pol(O[n].a, bang(n, T)), COL[n], n, k * O[n].a > 30 ? 7 : 4.5, -13);
    }
  R.ob.forEach((o, j) => {
    if (o.b != b) return;
    const z = (o.g ? O[b].R : o.r) * k;
    if (!o.g && o.r < far)
      s += `<circle cx="${cx}" cy="${cy}" r="${z}" fill="none" stroke="${sc(o.no - 1)}" stroke-width="2"/>`;
    const own = R.P.some((p) => p.own && p.o == o),
      up = own && r.o.filter((w) => w.l.Y.own || w.l.X.own);
    if (own && !(T >= up[0].dock && T <= up[up.length - 1].G)) return;
    if (z > 12) top += mark(spot(o, T), sc(o.no - 1), own ? "Mother ship" : o.no, o.g ? 6 : 8, -12);
  });
  // this run's path seen from here
  for (const z of r.ph) {
    if (frameOf(z) != b || z.k == "load" || z.k == "wait" || (z.r.hold && z.k == "circ2")) continue;
    const lap = z.k == "circ" ? z.r.Tp : z.k == "circ2" ? z.r.Tb : z.b - z.a,
      N = z.k == "up" || z.k == "down" ? 24 : 90,
      at = [];
    for (let j = 0; j <= N; j++) at.push(ship(z, z.a + lap * even(z, j / N)));
    const now = z === p;
    s += `<path d="${D(at)}" class="${now ? "cir" : "plan"}" ${now ? "" : 'opacity=".75"'}/>`;
    if (now && (z.k == "trip" || z.k == "up" || z.k == "down")) {
      const f = (T - z.a) / (z.b - z.a),
        d = [];
      for (let j = 0; j <= N; j++) {
        const u = even(z, j / N);
        if (u < f) d.push(ship(z, z.a + (z.b - z.a) * u));
      }
      d.push(ship(z, T));
      s += `<path d="${D(d)}" class="cir" style="stroke-width:5"/>`;
    }
  }
  s += top;
  q.forEach((w, j) => {
    if (j != i && !(T >= w.L && T <= w.end)) return;
    const y = j == i ? p1 : phase(w, T),
      at = j == i && !p ? spot(w.o[0].l.X.o, T) : null,
      f = frameOf(y);
    let v = null;
    if (at && f == b) v = at;
    else if (f == b) v = ship(y, T);
    else {
      const c = inside(f, b);
      if (c) v = pol(O[c].a, bang(c, T));
    }
    if (v) s += mark(v, "var(--ship)", q.length > 1 ? "Ship " + (j + 1) : "Ship", j == i ? 6 : 4.5, 20);
  });
  E(id).innerHTML = s;
}
// ---- timelines
const KN = { circ: "c", circ2: "c", trip: "f", in: "f", past: "f", up: "f", down: "f", load: "l", wait: "w" },
  FI = {
    c: 'fill="var(--ship)" opacity=".32"',
    f: 'fill="var(--ship)"',
    l: 'fill="var(--ink)"',
    w: 'fill="var(--soft)" opacity=".55"',
  };
function bars(Q, y, h, X, end, old) {
  let d = { c: "", f: "", l: "", w: "", x: "" },
    ln = [];
  for (const r of Q) {
    if (r.L > end) break;
    let j = ln.findIndex((e) => e <= r.L + 1);
    if (j < 0) j = ln.length;
    ln[j] = r.end;
    r.lane = j;
  }
  const hh = h / Math.max(1, ln.length);
  let n = 0;
  for (const r of Q) {
    if (r.L > end) break;
    const y0 = y + r.lane * hh,
      y1 = y0 + Math.max(2, hh - (ln.length > 1 ? 2 : 0));
    if (r.end <= end) n++;
    const bad = old && r.o.some((z) => z.miss || z.miss0);
    for (const p of r.ph) {
      if (p.a > end) break;
      const a = X(p.a),
        b = Math.max(X(p.b), a + (p.k == "trip" ? (old ? 3 : 0.8) : 0));
      if (b - a < 0.25) continue;
      d[bad && KN[p.k] == "f" ? "x" : KN[p.k]] +=
        `M${a.toFixed(1)} ${y0.toFixed(1)}H${b.toFixed(1)}V${y1.toFixed(1)}H${a.toFixed(1)}Z`;
    }
  }
  return {
    n,
    s: `<path d="${d.w}" ${FI.w}/><path d="${d.c}" ${FI.c}/><path d="${d.f}" ${FI.f}/><path d="${d.l}" ${FI.l}/><path d="${d.x}" fill="var(--soft)"/>`,
  };
}
let ENDS = {};
const cad = (Q) => (Q.length > 1 ? (Q[Q.length - 1].end - Q[0].end) / (Q.length - 1) : null);
// how many ships the time between deliveries is averaged over: where good and bad launches come in long rows, more of them
const many = (R) => (R.legs.every((l) => l.kind != "cross") ? 200 : R.legs.some((l) => l.c && l.c.P > 20 * KY) ? 18 : 6),
  gaps = (Q) => Q.slice(1).map((r, i) => r.end - Q[i].end);
let x0 = 0,
  x1 = 1;
function lines() {
  const W = E("rtl").clientWidth || 1160,
    sm = W < 700,
    rowsH = sm ? 66 : 48;
  x0 = sm ? 0 : 236;
  x1 = W - (sm ? 0 : 118);
  const X = (u) => x0 + (x1 - x0) * Math.min(1, Math.max(0, (u - T0) / (END - T0)));
  let s = "",
    y = sm ? 20 : 4;
  MO.forEach(([m, n]) => {
    const Q = RU[m] || [],
      c = cad(RU[m + "N"] || Q);
    if (sm) y += 0;
    s += `<rect x="${x0}" y="${y}" width="${x1 - x0}" height="36" fill="var(--sea)" opacity=".45"/>`;
    const b = bars(Q, y, 36, X, END, m == "old");
    s +=
      b.s +
      `<text x="0" y="${sm ? y - 5 : y + 24}" style="font-size:${sm ? 14 : 15.5}px;font-weight:800">${n}</text><text x="${W}" y="${sm ? y - 5 : y + 24}" text-anchor="end" style="font-size:15px;font-weight:800">${c ? "every " + sh(c) : Q.length ? "once" : only() ? "" : "never"}</text>`;
    if (!Q.length)
      s += `<text x="${x0 + 10}" y="${y + 23}">${m == "old" && only() ? "Not worked out for this example" : "No fitting launch in 4,096 days"}</text>`;
    else if (Q[0].L > END)
      s += `<text x="${x0 + 10}" y="${y + 23}">First launch on ${ck(Q[0].L - T0).split(",")[0]}, after the end of this chart</text>`;
    y += rowsH;
  });
  y += sm ? -18 : -4;
  s +=
    axis(x0, x1, y, END - T0, sm ? 4 : 8, 14) +
    `<g id="rph"><path d="M0 0V${y}" stroke="var(--ink)" stroke-width="2.5"/></g>`;
  E("rtl").setAttribute("viewBox", `0 0 ${W} ${y + 30}`);
  E("rtl").innerHTML = s;
  DR = X;
}
let ri = -1;
function one() {
  const Q = K();
  if (!Q.length) {
    E("rone").innerHTML = "";
    E("rtab").innerHTML = "";
    E("ronet").textContent = "";
    return;
  }
  const i = run(),
    r = Q[i],
    W = E("rone").clientWidth || 1160;
  ri = i;
  const X = (u) => (W * (u - r.L)) / (r.end - r.L);
  let s = bars([r], 0, 40, X, r.end, mo == "old").s;
  E("rone").setAttribute("viewBox", `0 0 ${W} 46`);
  E("rone").innerHTML = s + `<g id="rp1"><path d="M0 0V46" stroke="var(--ink)" stroke-width="2.5"/></g>`;
  E("ronet").textContent = `Ship ${i + 1}: ${dur(r.end - r.L)} from start to end`;
  E("rtab").innerHTML =
    '<thead><tr><th class="l">Part of the flight</th><th>Starts</th><th>Takes</th></tr></thead><tbody>' +
    r.ph
      .map((p, j) => {
        const w = why2(p),
          z = p.r,
          k =
            p.k == "down" ||
            (p.k == "trip" && !z.l.Y.g && z.nb == 0) ||
            (p.k == "circ2" && !z.l.Y.g) ||
            z.l.kind == "hop",
          ms =
            mo == "old" && k && z.miss
              ? `<br><b>${z.miss >= 1e9 ? `${The(z.l.c.k2 || z.l.c.k1 || z.l.Y.b)} is somewhere else` : `${cap(nm(z.l.Y))} is ${km(Math.round(z.miss / 1e3))} away`}</b>`
              : mo == "old" && z.miss0 && (!j || r.ph[j - 1].r !== z)
                ? `<br><b>${cap(nm(z.l.X))} is ${km(Math.round(z.miss0 / 1e3))} away</b>`
                : "";
        return `<tr data-j="${j}"><td class="l"><button type="button" class="ln">${what(p)}</button>${w ? `<br><small>${w}</small>` : ""}${ms}</td><td>${ck(p.a - T0)}</td><td>${dur(p.b - p.a)}</td></tr>`;
      })
      .join("") +
    "</tbody>";
}
function how() {
  E("rhow").innerHTML =
    "<thead><tr><th>Trip</th><th>Today's game</th><th>Ideal</th><th>State</th></tr></thead><tbody>" +
    methods(R)
      .map(
        (m) =>
          `<tr><td><b>${cap(nm(m.l.X))} to ${nm(m.l.Y)}</b><br><small>${m.id}</small></td><td>${m.old}</td><td>${m.plan}</td><td>${m.st}</td></tr>`,
      )
      .join("") +
    "</tbody>";
}
function nums() {
  const Q = K(),
    f = E("rfig");
  if (!Q.length) {
    f.innerHTML = "";
    E("rbad").textContent =
      mo == "old" && only()
        ? "Today's game is not worked out for this example. Look at Ideal."
        : mo == "old" ? "Today no launch day fits: every place has to be right by itself." : "No launch found.";
    return;
  }
  const n = Q.length,
    av = (g) => Q.reduce((a, r) => a + g(r), 0) / n,
    sum = (r, ...k) => r.ph.reduce((a, p) => a + (k.includes(p.k) ? p.b - p.a : 0), 0),
    // waits at the edge of a planet's space, drawn as no laps
    far = (r) =>
      r.ph.reduce((a, p) => a + (p.k == "circ2" && p.r.hold ? p.b - p.a : 0), 0),
    x = av((r) => r.o.reduce((a, z) => a + z.x, 0)),
    N = RU[mo + "N"] || Q,
    c = cad(N),
    g = gaps(N),
    lo = Math.min(...g),
    hi = Math.max(...g),
    tot = av((r) => r.end - r.L);
  f.innerHTML = [
    [c ? dur(c) : "only once", `between deliveries, on average${c && hi > 1.5 * lo ? ` (from ${dur(lo)} to ${dur(hi)})` : ""}`],
    [dur(tot), "for one ship, from start to end"],
    [dur(av((r) => sum(r, "trip", "in", "up", "down"))), "of that is flying"],
    [dur(av((r) => sum(r, "circ", "circ2") - far(r))), "is circling"],
    [dur(av((r) => sum(r, "wait") + far(r))), "is waiting: docked, on the ground or far out"],
    [x >= 0.05 ? nf(x, x < 10 ? 1 : 0) + " m/s" : "none", "extra fuel per run"],
  ]
    .map(([b, s]) => `<div><b>${b}</b>${s}</div>`)
    .join("");
  let W = null;
  for (const r of Q) for (const p of r.ph) if (p.k != "trip" && p.k != "in" && p.k != "load" && (!W || p.b - p.a > W.b - W.a)) W = p;
  const idle = c && !R.over ? c - tot : 0,
    first = R.legs[0];
  let s =
    W && W.b - W.a > 3600
      ? `Longest wait: ${dur(W.b - W.a)}. ${what(W)}${why2(W) ? ", " + why2(W) : ""}.`
      : "No long waits inside the flight.";
  if (idle > c * 0.25 && idle > 7200) s += ` Between two ships ${nm(first.X)} waits ${dur(idle)} for the next launch.`;
  if (R.over && mo != "old")
    s += " One flight takes longer than the wait for the next launch window, so several ships are under way at once.";
  if (mo == "old") {
    const m = new Set();
    Q.forEach((r) =>
      r.o.forEach((z, j) => {
        if (z.miss) m.add(z.l.Y.o.no);
        if (z.miss0) m.add(z.l.X.o.no);
      }),
    );
    if (m.size)
      s += ` The ship misses stop ${[...m].sort().join(" and ")} in at least one run, because ${Q.some((r) => r.near) ? "today's game finds no launch where everything fits, so it takes the closest one" : "today's game does not check it"}.`;
  }
  E("rbad").textContent = s;
}
// ---- compute
function solve() {
  const keep = mo;
  try {
    R = build(ST, BK);
  } catch (e) {
    R = null;
  }
  RU = {};
  stopR();
  if (R) {
    T0 = 0;
    R.over = false;
    setEnds(R, ST);
    const n = runsNew(R, 6),
      o = only() ? [] : runsOld(R, 6),
      L = (q) => (q.length ? q[Math.min(4, q.length - 1)].end : 0);
    T0 = R.end0;
    const base = L(n);
    END = base ? base : L(o);
    if (o.length > 2 && o[2].end < T0 + 5 * (END - T0)) END = Math.max(END, o[2].end);
    END = T0 + (END - T0) * 1.02;
    ENDS = { plan: END, old: o.length ? Math.max(END, T0 + (o[Math.min(2, o.length - 1)].end - T0) * 1.02) : END };
    END = ENDS.old;
    const fill = (q, f) => {
      for (let z = 0; z < 6 && q.length > 5 && q.length < 1500 && q[q.length - 1].end < END; z++) {
        const n = q.length;
        q = f(R, Math.min(1500, Math.ceil((1.05 * n * (END - T0)) / (q[n - 1].end - T0)) + 3));
        if (q.length <= n) break;
      }
      return q;
    };
    const N = many(R);
    RU.planN = N > 6 ? runsNew(R, N) : n;
    RU.oldN = N > 6 && o.length ? runsOld(R, N) : o;
    R.over = false;
    runsNew(R, 6);
    RU.plan = fill(n, runsNew);
    RU.old = o.length ? fill(o, runsOld) : o;
    END = ENDS[mo];
  }
  T = K().length ? K()[0].L : T0;
  if (!R) RU = {};
  show();
  clearTimeout(detail.h);
  detail.h = setTimeout(() => {
    detail();
    compare();
    if (toLink.on) toLink();
  }, 150);
}
function show() {
  if (!R) {
    E("rorb").innerHTML = '<text x="280" y="250" text-anchor="middle">No flight found between these places</text>';
    E("rtl").innerHTML = E("rone").innerHTML = E("rtab").innerHTML = E("rfig").innerHTML = E("rhow").innerHTML = "";
    E("rsay").textContent = "";
    E("rbad").textContent = "";
    return;
  }
  const bs = bodiesIn();
  if (vw != "auto" && !bs.includes(vw)) vw = "auto";
  E("rvw").innerHTML = [["auto", "Follow the ship"], ...bs.map((b) => [b, The(b)])]
    .map(([v, l]) => `<button type="button" data-v="${v}" aria-pressed="${v == vw}">${l}</button>`)
    .join("");
  orbits();
  lines();
  nums();
  one();
  how();
  tickR();
}
// ---- the loiter orbit switches of the stops, and what is said about them
// the trip a switch of stop i belongs to: the way there (arr, via) or the way on (dep)
const legAt = (i, k) => R.legs[k == "dep" ? i : (i || ST.length) - 1];
function orbits() {
  const z = R.legs[R.legs.length - 1],
    old = mo == "old",
    need = new Set((RU.plan || []).flatMap((r) => r.o.map((q) => q.need).filter(Boolean))),
    bend = Math.max(0, ...(RU.plan || []).flatMap((r) => r.o.map((q) => Math.abs(q.bend || 0))));
  let fixed = 0;
  E("rst")
    .querySelectorAll("[data-sw]")
    .forEach((q) => {
      const k = q.dataset.p,
        l = legAt(+q.dataset.i, k);
      if (!l) return; // the cards are drawn again after a change of the list
      const free = k == "via" || ends(l)[k][1];
      q.value = +(k == "via" ? !!l.via : on(l, k));
      q.disabled = old || !free;
      q.parentNode.hidden = k == "via" && !(l == z && canVia(l));
      if (!free) fixed++;
    });
  const say = [];
  if (old) say.push("The loiter orbit switches of the stops say what the recorded flight did. They change the ideal flights only.");
  else {
    if (fixed) say.push("A grey loiter orbit switch cannot be changed on this route.");
    if (need.size)
      say.push(
        "In some windows a straight way costs too much fuel, so the ship still circles" +
          (need.has("both") || need.size > 1 ? "" : need.has("dep") ? " before it leaves" : " when it arrives") +
          ".",
      );
    if (R.legs.some((l) => l.tour)) {
      const Q = (RU.plan || []).map((q) => q.o.find((q) => q.speed != null)).filter(Boolean);
      say.push(
        `Flies every launch that fits closely, or the best one when none comes within 20 years. What does not fit is hidden at the edges of the planets' space: here corners of up to ${((n) => `${nf(n)} degree${n == 1 ? "" : "s"}`)(Math.round(Math.max(...Q.map((q) => q.tilt))))}, and speeds that differ by up to ${nf(Math.max(...Q.map((q) => q.speed)))} m/s in all.`,
      );
    } else if (bend >= 1) {
      const pl = the(z.Y.b);
      say.push(
        `${z.c.m2 ? `The path is aimed so that ${pl} is in place, so` : "Where aiming costs too much fuel,"} the recorded way in is turned to the landing place. The path then has a corner where ${pl}'s pull takes over, of up to ${nf(bend)} degrees here.` +
          (bend > 90 ? ` Above 90 degrees the ship would cross ${pl}'s space first, so its icon jumps to where the way in begins.` : ""),
      );
    }
  }
  E("rswn").textContent = say.join(" ");
}
function tickR() {
  const Q = K();
  if (!R) return;
  E("rt").value = ((T - T0) / (END - T0)) * 1000;
  E("rto").textContent = clk(T - T0);
  const g = E("rph");
  g && g.setAttribute("transform", `translate(${DR(T)} 0)`);
  if (!Q.length) {
    E("rsay").textContent = "";
    draw();
    return;
  }
  const i = run();
  if (i != ri) one();
  const r = Q[i],
    p = T < r.L ? null : phase(r, T),
    j = p ? r.ph.indexOf(p) : -1;
  E("rp1").setAttribute(
    "transform",
    `translate(${Math.min(1, Math.max(0, (T - r.L) / (r.end - r.L))) * (E("rone").clientWidth || 1160)} 0)`,
  );
  E("rtab")
    .querySelectorAll("tbody tr")
    .forEach((e, z) => e.classList.toggle("now", z == j));
  const w = p && why2(p);
  E("rsay").textContent = p
    ? `Ship ${i + 1}: ${what(p)[0].toLowerCase() + what(p).slice(1)}${w ? ", " + w : ""}. ${dur(p.b - T)} left.`
    : `Ship ${i + 1} is at ${nm(r.o[0].l.X)}. It leaves in ${dur(r.L - T)}.`;
  draw();
}
// Play follows the ship: on screen it moves at about PACE pixels a second, never slower than SLOW or faster than FAST; a short
// line across the picture takes a little longer. VIEW: half
// the width of the picture. STOP: the least seconds that a stop takes.
const PACE = 210,
  SLOW = 130,
  FAST = 290,
  VIEW = 226,
  STOP = 1.2;
// how far the picture reaches when it follows the ship
function reach(p1, r) {
  const l = p1.r.l,
    b = frameOf(p1);
  let m = O[b].R;
  if (p1.k == "past") return p1.r.near.far;
  if (p1.k == "in" && p1.r.way) return 1.5 * O[l.tour.M[0]].a;
  if (p1.k == "in") return 3.2 * O[l.Y.b].a;
  if (p1.k == "trip" && l.kind == "cross") return Math.max(m, l.c.r1, l.c.r2);
  for (const s of [l.X, l.Y]) if (s.b == b && !(l.kind == "cross" && s.b != frameOf(p1))) m = Math.max(m, s.o.r);
  for (const z of r.ph)
    if (z.r === p1.r && frameOf(z) == b && (z.k == "circ" || (z.k == "circ2" && !z.r.hold)))
      m = Math.max(m, otherEnd(z));
  return m;
}
// the next moment to show, dt seconds after u. a, b: the ends of this part; at: where the ship is; m: what the picture holds;
// lap: the time of one lap, of which `keep` laps are shown at either end of a long part and the rest is left out
// least: the shortest time for this part, z: the same for a stop, where the ship may stand still
function pace({ a, b, at, m, lap, keep, z, least }, u, dt) {
  if (lap && u > a + keep * lap && b - u > (keep + 1) * lap) u += Math.floor((b - u) / lap - keep) * lap;
  if (!dt) return u;
  if (!at(u)) return u + (dt * (b - a)) / z;
  const px = (x, y) => {
      const v = at(x),
        w = at(y);
      return (Math.hypot(v[0] - w[0], v[1] - w[1]) * VIEW) / m;
    },
    c = Math.min(b - a, lap || Infinity);
  let len = 0;
  for (let i = 0; i < 40; i++) len += px(a + (c * i) / 40, a + (c * (i + 1)) / 40);
  const f = least ? Math.min(1, len / PACE / least) : 1;
  let d = (dt * c) / Math.max(len / PACE / f, z || 0);
  for (let i = 0; i < 60 && px(u, u + d) > FAST * f * dt; i++) d *= 0.85;
  if (!z) for (let i = 0; i < 60 && u + d < b && px(u, u + d) < SLOW * f * dt; i++) d *= 1.15;
  return u + d;
}
function stopR() {
  go = false;
  E("rplay").textContent = "Play";
}
function stepR(n) {
  if (!go) return;
  const Q = K(),
    r = Q[run()],
    p = T < r.L ? null : phase(r, T),
    a = p ? p.a : Math.max(T0, ...Q.filter((z) => z.end < r.L).map((z) => z.end)),
    b = p ? p.b : r.L,
    dt = Math.min(0.1, Math.max(0, n - lt) / 1000),
    X = r.o[0].l.X.o,
    circ = p && (p.k == "circ" || p.k == "circ2"),
    still = !p || p.k == "load" || p.k == "wait";
  let x = pace(
    {
      a,
      b,
      at: p ? (u) => ship(p, u) : (u) => spot(X, u),
      m: p ? reach(p, r) : X.r,
      lap: circ ? (p.k == "circ" ? p.r.Tp : p.r.Tb) : still ? (p ? p.r.l.X.o : X).T : 0,
      keep: circ ? 3 : 0.25,
      least: p && p.k == "trip" ? 3 : 0,
      z: still ? STOP : p && !ship(p, T) ? 2.2 : 0,
    },
    T,
    dt,
  );
  if (x >= b) x = b + 0.01;
  T = x;
  lt = n;
  if (T >= END || T >= Q[Q.length - 1].end) {
    T = Math.min(END, Q[Q.length - 1].end);
    stopR();
  }
  tickR();
  if (go) requestAnimationFrame(stepR);
}
E("rplay").onclick = () => {
  if (go) return stopR();
  if (!K().length) return;
  if (T >= Math.min(END, K()[K().length - 1].end) - 1) T = T0;
  go = true;
  E("rplay").textContent = "Pause";
  lt = performance.now();
  requestAnimationFrame(stepR);
};
E("rt").oninput = (e) => {
  stopR();
  T = T0 + (e.target.value / 1000) * (END - T0);
  tickR();
};
E("rtl").onclick = (e) => {
  const b = E("rtl").getBoundingClientRect(),
    x = e.clientX - b.left;
  if (x < x0 - 6 || x > x1 + 6) return;
  stopR();
  T = T0 + Math.max(0, Math.min(1, (x - x0) / (x1 - x0))) * (END - T0);
  tickR();
};
E("rone").onclick = (e) => {
  const Q = K();
  if (!Q.length) return;
  const b = E("rone").getBoundingClientRect(),
    r = Q[run()];
  stopR();
  T = r.L + ((e.clientX - b.left) / b.width) * (r.end - r.L);
  tickR();
};
E("rtab").onclick = (e) => {
  const q = e.target.closest("tr[data-j]");
  if (!q) return;
  stopR();
  const p = K()[run()].ph[+q.dataset.j];
  T = p.a + (p.b - p.a) * 0.3;
  tickR();
};
E("rvw").onclick = (e) => {
  const b = e.target.closest("button");
  if (!b) return;
  vw = b.dataset.v;
  E("rvw")
    .querySelectorAll("button")
    .forEach((z) => z.setAttribute("aria-pressed", z === b));
  draw();
};
const modes = () => seg("rmo", MO, mo, (v) => {
  mo = v;
  END = ENDS[v];
  stopR();
  T = K().length ? K()[0].L : T0;
  ri = -1;
  show();
  toLink();
});
modes();
// ---- the list of stops
function edit() {
  E("rst").innerHTML =
    ST.map((s, i) => {
      const last = i == ST.length - 1 && !BK,
        d = (n) => `data-i="${i}" data-p="${n}"`,
        sw = (n, t) =>
          `<label>${t}<select data-sw ${d(n)}><option value="1">Loiter orbit</option><option value="0">No loiter orbit</option></select></label>`;
      return `<li><div class="sh"><i style="background:${sc(R && R.P[i] ? R.P[i].o.no - 1 : i)}">${R && R.P[i] ? R.P[i].o.no : i + 1}</i><b>${i ? (last ? "Ends here" : "Stop") : "Starts here"}</b><span class="mv">${i ? `<button type="button" ${d("up")} aria-label="Move place ${i + 1} up">Up</button>` : ""}${ST.length > 2 ? `<button type="button" ${d("del")} aria-label="Remove place ${i + 1}">Remove</button>` : ""}</span></div>
<div class="sf"><label>Body<select ${d("b")}>${GR.map((g) => g.map((n, z) => `<option value="${n}" ${n == s.b ? "selected" : ""}>${z ? "\u00a0\u00a0" : ""}${n}</option>`).join("")).join("")}${s.b == DOT ? `<option selected>${DOT}</option>` : ""}</select></label><label>Place<select ${d("g")}>${s.b == DOT ? "" : '<option value="0">Orbit</option>'}${hasGround(s.b) ? `<option value="1" ${s.g ? "selected" : ""}>${s.b == DOT ? "Docked" : "Ground"}</option>` : ""}</select></label></div>
<div class="sf">${i || BK ? sw("arr", "On arrival") + sw("via", `On the way, round ${the(O[s.b].par)}`) : ""}${last ? "" : sw("dep", "Before leaving")}</div>
${s.b == DOT ? "" : s.g ? `<label class="l">Latitude: <output id="rla${i}">${lat(s.lat)}</output><input type="range" min="-85" max="85" step="1" value="${s.lat}" ${d("lat")}></label><label class="l">Longitude: <output id="rlo${i}">${lon(s.lon)}</output><input type="range" min="-180" max="180" step="1" value="${s.lon}" ${d("lon")}></label>${i || !rising() ? "" : `<label class="l">Your recorded flight waited in a low orbit: <output id="rwl0">${laps(s.wl)}</output><input type="range" min="0" max="10" step="1" value="${s.wl || 0}" ${d("wl")}></label>`}` : `<label class="l">Height: <output id="rh${i}">${km(s.h)}</output><input type="range" min="0" max="1000" step="any" value="${h2s(s.b, s.h)}" ${d("h")}></label>`}</li>`;
    }).join("") + `<li class="ad"><button type="button" id="radd">Add a stop</button></li>`;
  if (R) orbits();
}
const rising = () => ST[0].g && ST[1] && !ST[1].g && ST[1].b == ST[0].b,
  laps = (n) => (n ? `${n} lap${n > 1 ? "s" : ""}` : "not at all");
const lat = (v) => (Math.abs(v) < 0.5 ? "equator" : `${nf(Math.abs(v), v % 1 ? 1 : 0)}° ${v < 0 ? "south" : "north"}`),
  lon = (v) => `${nf(Math.abs(v), v % 1 ? 1 : 0)}° ${v < 0 ? "west" : "east"}`;
const fixS = () => {
    for (let i = 1; i < ST.length; i++)
      if (keyOf(ST[i]) == keyOf(ST[i - 1])) {
        const s = ST[i];
        if (s.g) s.lon = s.lon > 150 ? s.lon - 30 : s.lon + 30;
        else s.h = s.h == O[s.b].mid ? O[s.b].lo : O[s.b].mid;
      }
  },
  redo = () => {
    fixS();
    E("rex")
      .querySelectorAll("button")
      .forEach((b) => b.setAttribute("aria-pressed", false));
    solve();
    edit();
  };
const spot0 = (s) => {
  const k = s.b == "Kerbin";
  s.lat = k ? KSC.lat : 0;
  s.lon = k ? KSC.lon : 0;
};
// slingshots and mother ships belong to the examples: another list of stops is an ordinary route
const plain = () => ST.forEach((z) => ((z.past = z.tour = z.own = null), z.b == DOT && Object.assign(z, OR("Kerbin", 100))));
E("rst").onchange = (e) => {
  const q = e.target,
    s = ST[q.dataset.i],
    p = q.dataset.p;
  if (!s || q.type == "range") return;
  if (p == "b") {
    plain();
    s.dep = s.arr = s.via = null;
    s.b = q.value;
    s.h = O[s.b].lo;
    if (!hasGround(s.b)) s.g = 0;
    if (s.g) spot0(s);
  } else if (p == "g") {
    if (s.past || s.own) plain();
    s.g = +q.value;
    s.h = s.h || O[s.b].lo;
    if (s.g) spot0(s);
  } else if (q.dataset.sw != null) {
    s[p] = q.value == "1";
    ri = -1;
    return solve();
  }
  redo();
  const f = E("rst").querySelector(`[data-i="${q.dataset.i}"][data-p="${p}"]`);
  f && f.focus();
};
E("rst").oninput = (e) => {
  const q = e.target,
    s = ST[q.dataset.i],
    p = q.dataset.p,
    i = q.dataset.i;
  if (!s || q.type != "range") return;
  if (p == "h") {
    s.h = s2h(s.b, +q.value);
    // near another stop it is the same station, but not next to it in the list
    const at = ST.indexOf(s),
      next = (z) => z && !z.g && z.b == s.b && z.h == s.h,
      z = ST.find((z, j) => Math.abs(j - at) > 1 && !z.g && z.b == s.b && Math.abs(z.h - s.h) < 0.03 * (z.h + s.h));
    if (z) s.h = z.h;
    for (let v = +q.value, d = v < 500 ? 5 : -5; next(ST[at - 1]) || next(ST[at + 1]); ) s.h = s2h(s.b, (v += d));
    E("rh" + i).textContent = km(s.h);
  } else if (p == "wl") {
    s.wl = +q.value;
    E("rwl0").textContent = laps(s.wl);
  } else {
    s[p] = +q.value;
    if (s.b == "Kerbin" && Math.abs(s.lat - KSC.lat) < 0.6 && Math.abs(s.lon - KSC.lon) < 0.6) {
      s.lat = KSC.lat;
      s.lon = KSC.lon;
    }
    E(p == "lat" ? "rla" + i : "rlo" + i).textContent = (p == "lat" ? lat : lon)(s[p]);
  }
  clearTimeout(solve.h);
  solve.h = setTimeout(() => {
    const k = (a, b) => keyOf(a) == keyOf(b);
    if (ST.some((z, j) => j && k(z, ST[j - 1]))) return;
    solve();
  }, 60);
};
E("rst").onclick = (e) => {
  const b = e.target.closest("button");
  if (!b) return;
  if (b.id == "radd") {
    const l = ST[ST.length - 1];
    if (l.b == DOT) ST.push(OR("Kerbin", 100));
    else ST.push({ ...l, past: null, tour: null, own: null, g: l.g ? 0 : l.g, h: l.g ? O[l.b].lo : O[l.b].mid, stay: 10, dep: null, arr: null, via: null });
    return redo();
  }
  const i = +b.dataset.i;
  plain();
  if (b.dataset.p == "del") ST.splice(i, 1);
  else ST.splice(i - 1, 0, ...ST.splice(i, 1));
  redo();
};
{
  let n = 0;
  E("rex").innerHTML =
    EXR.map(([t, f], i) =>
      f
        ? `<button type="button" data-i="${i}">${++n}. ${t}</button>`
        : `${i ? "</div></div>" : ""}<div><p class="l">${t}</p><div class="exg">`,
    ).join("") + "</div></div>";
}
function load(i) {
  ST = EXR[i][1]();
  BK = false;
  vw = "auto";
  solve();
  edit();
  E("rex")
    .querySelectorAll("button")
    .forEach((b) => b.setAttribute("aria-pressed", i == b.dataset.i));
}
E("rex").onclick = (e) => {
  const b = e.target.closest("button");
  if (b) load(+b.dataset.i);
};
let ow = innerWidth;
addEventListener("resize", () => {
  if (innerWidth != ow) {
    ow = innerWidth;
    show();
  }
});
// ---- every choice of the loiter orbits of this route, side by side
const LOITER = 6; // switches at most: 64 rows
function choices() {
  const o = [];
  if (R)
    R.legs.forEach((l, i) => {
      if (ends(l).dep[1]) o.push([i, "dep"]);
      if (i == R.legs.length - 1 && canVia(l)) o.push([(i + 1) % ST.length, "via"]);
      if (ends(l).arr[1]) o.push([(i + 1) % ST.length, "arr"]);
    });
  return o;
}
const isOn = ([i, k]) => +(k == "via" ? !!legAt(i, k).via : on(legAt(i, k), k));
let cjob = 0;
function compare() {
  const me = ++cjob,
    all = choices(),
    F = all.slice(0, LOITER),
    open = E("rcmp").open;
  E("rcmp").hidden = !F.length;
  if (!F.length || !open) return;
  const now = F.map(isOn).join(""),
    rows = [];
  const draw = () => {
    if (me != cjob) return;
    const S = [...rows].sort((a, b) => a.c - b.c || a.tot - b.tot || a.x - b.x);
    E("rcmpt").innerHTML =
      `<thead><tr>${F.map(([i, k]) => `<th class="l">Stop ${i + 1}, ${k == "dep" ? "before leaving" : k == "arr" ? "on arrival" : "on the way, round " + the(legAt(i, k).c.k2)}</th>`).join("")}<th>Between deliveries</th><th>One flight</th><th>Extra fuel</th><th></th></tr></thead><tbody>` +
      S.map(
        (r) =>
          `<tr${r.key == now ? ' class="on"' : ""}>${[...r.key].map((v) => `<td class="l">${+v ? "Loiter orbit" : "None"}</td>`).join("")}<td>${r.c < Infinity ? dur(r.c) : "only once"}</td><td>${dur(r.tot)}</td><td>${r.x >= 0.05 ? nf(r.x, r.x < 10 ? 1 : 0) + " m/s" : "none"}</td><td>${r.key == now ? "shown" : `<button type="button" data-key="${r.key}">Show</button>`}</td></tr>`,
      ).join("") +
      "</tbody>";
    E("rcmpn").textContent =
      (rows.length < 2 ** F.length ? "Working out the rest... " : "") +
      "Shortest time between deliveries first, ideal timing. Where a flight without a loiter orbit costs too much fuel, the ship circles after all." +
      (all.length > LOITER ? ` This route has ${all.length} switches; only the first ${LOITER} are compared.` : "");
  };
  let n = 0;
  const step = () => {
    if (me != cjob) return;
    for (const t = Date.now(); n < 2 ** F.length && Date.now() - t < 60; n++) {
      const key = F.map((_, j) => ((n >> j) & 1 ? 0 : 1)).join(""),
        S = ST.map((s) => ({ ...s }));
      F.forEach(([i, k], j) => (S[i][k] = key[j] == "1"));
      const r = build(S, BK);
      setEnds(r, S);
      const q = runsNew(r, many(r));
      if (!q.length) continue;
      const av = (f) => q.slice(0, 6).reduce((a, r) => a + f(r), 0) / Math.min(6, q.length);
      rows.push({ key, c: cad(q) || Infinity, tot: av((r) => r.end - r.L), x: av((r) => r.o.reduce((a, z) => a + z.x, 0)) });
    }
    draw();
    if (n < 2 ** F.length) setTimeout(step, 0);
  };
  step();
}
E("rcmp").ontoggle = compare;
E("rcmpt").onclick = (e) => {
  const b = e.target.closest("button");
  if (!b) return;
  choices()
    .slice(0, LOITER)
    .forEach(([i, k], j) => (ST[i][k] = b.dataset.key[j] == "1"));
  ri = -1;
  solve();
};
// ---- the whole setup in the address of the page, so that it can be kept as a bookmark or sent
const num = (v) => +(+v).toFixed(4);
function toLink() {
  const bit = (v) => (v == null ? "" : +v);
  const s = ST.map((s) =>
    [s.b, s.g ? "g" : "o", ...(s.g ? [num(s.lat), num(s.lon)] : [num(s.h), ""]), bit(s.dep), bit(s.arr), bit(s.via), s.wl || "", s.past || "", s.tour || "", s.own ? 1 : ""].join(",").replace(/,+$/, ""),
  ).join(";");
  const shape = !E("stagesec").hidden && A.b == Z.b && (A.hi != A.h || Z.hi != Z.h || Z.tilt) ? "&shape=" + [A.hi, Z.hi, Z.tilt, Z.turn].map(num).join(",") : "";
  try {
    history.replaceState(null, "", "#stops=" + encodeURIComponent(s).replace(/%2C/g, ",").replace(/%3B/g, ";") + (mo == "old" ? "&today" : "") + shape);
  } catch (e) {} // a page inside another one may not change its address
}
function fromLink() {
  let m, h;
  try {
    h = decodeURIComponent(location.hash);
  } catch (e) {
    return false;
  }
  if (!(m = /^#stops=([^&]+)/.exec(h))) return false;
  const lim = (v, a, b) => Math.min(b, Math.max(a, +v || 0)),
    bit = (v) => (v == "1" ? true : v == "0" ? false : null);
  const S = m[1].split(";").slice(0, 8).map((t) => {
    const [b, g, p, q, dep, arr, via, wl, past, tour, own] = t.split(",");
    if (!NAMES.includes(b) && b != DOT) return null;
    const s = g == "g" && hasGround(b) ? GD(b, lim(p, -85, 85), lim(q, -180, 180)) : OR(b, b == DOT ? +p || 0 : lim(p, hmin(b), hmax(b)));
    if (b == DOT && g == "g") s.g = 1;
    Object.assign(s, { dep: bit(dep), arr: bit(arr), via: bit(via), wl: lim(wl, 0, 10) });
    if (NAMES.includes(past)) s.past = past;
    if (Object.hasOwn(TOURS, tour || "")) s.tour = tour;
    if (own == "1") s.own = 1;
    return s;
  });
  if (S.length < 2 || S.includes(null)) return false;
  const old = ST;
  ST = S;
  BK = false;
  vw = "auto";
  mo = /&today(&|$)/.test(h) ? "old" : "plan";
  if (!ST.some((s) => s.past || s.tour || s.own || s.b == DOT)) fixS();
  solve();
  if (!R) {
    ST = old;
    solve();
    return false;
  }
  modes();
  edit();
  E("rex")
    .querySelectorAll("button")
    .forEach((b) => b.setAttribute("aria-pressed", false));
  const d = /&shape=([-\d.,]+)/.exec(h);
  if (d) {
    clearTimeout(detail.h);
    detail();
    const [a, z, i, u] = d[1].split(",").map(Number);
    if (pair() && A.b == Z.b && [a, z, i, u].every(Number.isFinite)) {
      if (!A.g) A.hi = lim(a, A.h, hmax(A.b));
      Object.assign(Z, { hi: lim(z, Z.h, hmax(Z.b)), tilt: lim(i, 0, 180), turn: lim(u, 0, 355) });
      use(now2());
    }
  }
  toLink();
  return true;
}
addEventListener("hashchange", fromLink);
E("rlink").onclick = async () => {
  toLink();
  let ok = true;
  try {
    await navigator.clipboard.writeText(location.href);
  } catch (e) {
    ok = false;
  }
  E("rlinkn").textContent = ok ? "Copied. Opening the link shows this setup again." : "The address of this page is the link: copy it from the address bar.";
  clearTimeout(toLink.h);
  toLink.h = setTimeout(() => (E("rlinkn").textContent = ""), 6000);
};
// ---- the part "Two stops in detail": it follows the route when the route is one pair that it can show
const pair = () => {
  if (!R || BK || ST.length != 2 || only()) return null;
  const [a, z] = ST;
  return z.g || (a.g && a.b != z.b) ? null : [a, z];
};
function detail() {
  const p = pair();
  E("stagesec").hidden = !p;
  E("detno").hidden = !!p;
  if (!p) return stop();
  const [a, z] = p,
    same_ = (s, o) => s.b == o.b && (o.g ? !!s.g : !s.g && s.h == o.h);
  if (same_(A, a) && same_(Z, z)) return tline();
  // the shapes that were set stay while only a height changes
  const keep = A.b == a.b && !A.g == !a.g && Z.b == z.b && a.b == z.b,
    hi = (s, h) => (keep && s.hi > s.h ? Math.max(s.hi, h) : h);
  A = { b: a.b, g: !!a.g, h: a.g ? O[a.b].lo : a.h, hi: a.g ? O[a.b].lo : hi(A, a.h) };
  Z = { b: z.b, h: z.h, hi: hi(Z, z.h), tilt: keep ? Z.tilt : 0, turn: keep ? Z.turn : 0 };
  use(now2());
}
toRoute = () => {
  ST = [A.g ? (A.b == "Kerbin" ? ksc() : GD(A.b, 0, 0)) : OR(A.b, A.h), OR(Z.b, Z.h)];
  BK = false;
  vw = "auto";
  E("rex")
    .querySelectorAll("button")
    .forEach((b) => b.setAttribute("aria-pressed", false));
  solve();
  edit();
};
if (!fromLink()) {
  load(1);
  const p = K()[1].ph.find((z) => z.k == "trip");
  T = p.a + 0.45 * (p.b - p.a);
  tickR();
}
setTimeout(() => (toLink.on = true), 400); // the plain address stays until something is changed
window.RT = {
  ship,
  frameOf,
  bang,
  get K() {
    return K();
  },
  draw,
  get R() {
    return R;
  },
  get RU() {
    return RU;
  },
  get END() {
    return END;
  },
  get T0() {
    return T0;
  },
  load,
  set(v) {
    T = v;
    tickR();
  },
  mode(m) {
    mo = m;
    END = ENDS[m];
    show();
  },
  view(v) {
    vw = v;
    draw();
  },
  st(a, b) {
    ST = a;
    BK = b;
    solve();
    edit();
  },
};
