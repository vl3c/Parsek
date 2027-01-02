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
  loop = () => REP == "loop" && tab != "s",
  // the word for one flight of the mission
  copy1 = () => (loop() ? "Copy " : "Ship "),
  // what the game does with this example (game.js), while that is what is shown
  real = () => (mo == "old" && RU.game && RU.game.Q ? RU.game : null);
let REP = "route", // what is replayed: a supply route, or a looped mission (only shown: no fuel, no cargo)
  sel = null; // the ship that was picked, else the oldest one that is still flying is shown
// ---- names: every place by what it is and by its number in the list of stops
function named(R) {
  const more = (p) => new Set(R.P.filter((q) => q.b == p.b && !q.g && !q.own).map((q) => q.h)).size > 1;
  for (const p of R.P)
    p.name = p.own
      ? "the mother ship"
      : (p.b == DOT ? "the Sun station" : isKSC(p) ? (p.o.no > 1 ? "the depot at the Space Center" : "the Space Center") : `${p.b} ${p.g ? "base" : "station" + (more(p) ? " at " + km(p.h) : "")}`) + ` (${p.o.no})`;
}
const isKSC = (s) => s.g && s.b == "Kerbin" && Math.abs(s.lat + 0.1) < 0.3 && Math.abs(s.lon + 74.6) < 0.6,
  nm = (p) => p.name || "a low orbit round " + the(p.b),
  bare = (p) => nm(p).replace(/ \(\d+\)$/, "");
// ---- why a wait happens
const inPlace = (l) => {
    const c = l.c;
    if (l.kind != "cross") return `${nm(l.Y)} is in place`;
    if (c.turn)
      return c.m1
        ? `${the(outer(c.C1).m)} is in the right place for ${the(c.k2)}`
        : `${c.k1 ? The(c.k1) : cap(nm(l.X))} and ${c.k2 ? the(c.k2) : nm(l.Y)} are in the right position to each other`;
    if (mo == "old") return `${the(c.k1 || c.k2)} is back at its recorded place`;
    return c.k2 ? `${nm(l.X)} is on the right side of ${the(c.anc)} to reach ${the(c.k2)}` : `${nm(l.Y)} will be in place when the ship gets there`;
  },
  cap = (s) => s[0].toUpperCase() + s.slice(1),
  low = (s) => (/^(The|A) /.test(s) ? s[0].toLowerCase() + s.slice(1) : s);
// a lap on the way out that is far longer than one near the body: the first half of the departure burn has been flown
const longLap = (p) => p.k == "circ" && p.r.n == 1 && p.r.l.kind == "cross" && !p.r.at && otherEnd(p) > 1.5 * p.r.l.X.o.r,
  // the moons that a pass by a planet goes by too
  passed = (l) => [l.Y.b, ...((l.tour && l.tour.by) || []).filter((n) => O[n].par == l.Y.b)],
  ms = (x) => nf(x, x < 10 ? 1 : 0) + " m/s";
function why2(p) {
  if (p.game) return whyGame(p);
  const w = p.way,
    part = w && w.ring && w.wait * w.ring.w > 0.35 && (w.ring.dir > 0 ? "after part of a lap in the low orbit" : "with part of a lap in its low orbit at the end");
  return [why3(p), part].filter(Boolean).join(", ");
}
function why3(p) {
  const r = p.r,
    l = r.l,
    X = l.X,
    Y = l.Y;
  if (p.k == "load") return X.own ? "the lander and the mother ship are together" : "the planned stop";
  if (p.k == "past") return `on the recorded path, turned to fit${Math.abs(r.near.burn) >= 20 ? `, with the recorded burn of ${ms(Math.abs(r.near.burn))} at its lowest point, ${lowKm(r.near, Y.b)} above the ground` : ""}`;
  if (p.k == "in" && r.way) return `past ${list(l.tour.M.slice(1))}, all in place again. A simple picture: the ship passes them at a greater distance than it really does`;
  if (p.k == "in" && !p.way) return `aimed so that ${the(l.Y.b)} is in place${Math.abs(r.turned) >= 1 ? `, and turned with it: a corner of ${turnedBy(r.turned)} at the edge of ${the(O[l.Y.b].par)}'s space${Math.abs(r.turned) > 90 ? ", where the icon jumps" : ""}` : ""}. A simple picture: how ${the(l.Y.b)} bends the path is not worked out`;
  if (p.k == "in" && p.way.then) return `aimed so that ${the(p.way.M)} is in place`;
  if (p.k == "in")
    return r.bend != null && Math.abs(r.bend) >= 1
      ? `${p.way && p.way.M ? `aimed so that ${the(p.way.M)} is in place. The way down is the recorded one, turned to the landing place, so the ship comes from another side` : "the recorded way in, turned to the landing place. The ship comes from another side"}: a corner of ${turnedBy(r.bend)} at the edge of ${the(Y.b)}'s space${Math.abs(r.bend) > 90 ? ", where the icon jumps" : ""}`
      : `aimed so that ${p.way.M ? the(p.way.M) : nm(Y)} is in place`;
  if (p.k == "out")
    return p.way.M || p.way.b != l.c.k1
      ? ""
      : r.out != null && Math.abs(r.out) >= 1
        ? `the recorded way out, turned with the launch site. The path round the Sun goes on in another direction: a corner of ${turnedBy(r.out)} at the edge of ${the(l.c.k1)}'s space`
        : `aimed from where ${nm(X)} is`;
  if (p.k == "up" && p.b - p.a > 2 * burnTime(X.b)) return `the climb takes about ${dur(burnTime(X.b))} of that, then it coasts`;
  if (p.k == "down" && p.b - p.a > 2 * burnTime(Y.b)) return `it coasts, and the landing takes about the last ${dur(burnTime(Y.b))}`;
  if (p.k == "trip" && l.from) return "without a stop there";
  if (p.k == "wait" && X.own) return `until ${Y.g ? `the way to ${nm(Y)} is right` : low(inPlace(l))}`;
  if (p.k == "off") return "today the ship leaves early and is held far out until the launch window";
  if (p.k == "circ" && r.at)
    return `until ${l.kind == "same" ? nm(Y) : l.c.k2 ? the(l.c.k2) : `the way to ${the(Y.b)} is right`}${l.kind == "same" || l.c.k2 ? " is in the right position" : ""}`;
  if (p.k == "circ")
    return l.w && mo == "old"
      ? oldTurned(R) ? "as recorded" : "your recorded laps, more or fewer of them so that " + nm(Y) + " is in place"
      : l.kind == "same"
        ? `until ${nm(Y)} is in place`
        : mo == "old"
          ? "as recorded"
          : `until ${low(inPlace(l))}` + (longLap(p) ? `. It is the first half of the burn to ${the(l.c.k2 || Y.b)}, up to ${km(round2((otherEnd(p) - O[X.b].R) / 1e3))} high` : "");
  if (p.k == "circ2")
    return r.hold
      ? `until ${l.c.m2 ? the(l.c.m2) + " is back at its recorded place" : Y.g ? "the landing site is under it" : nm(Y) + " comes round"}`
      : l.c && faces(l, Y)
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
            : `until circling can bring it to ${nm(Y)}`
          : "";
  if (p.k == "trip") {
    const e = Math.max(r.x, 0),
      aim = r.aim ? "on a path aimed so that both ends are in place" : "";
    if (loop()) return aim;
    if (mo == "plan" && tilt(l) && e >= 0.05) return `${ms(e)} for the change of plane on the way${aim ? ", " + aim : ""}`;
    return [aim, e >= 0.05 ? `${ms(e)} extra fuel in all` : ""].filter(Boolean).join(", ");
  }
  return "";
}
const lowKm = (n, b) => km(Math.round((n.r - O[b].R) / 1e3));
const turnedBy = (a) => some(Math.round(Math.abs(a)), "degree");
const round2 = (v) => {
  const p = 10 ** Math.max(0, Math.floor(Math.log10(v)) - 1);
  return Math.round(v / p) * p;
};
// less than one lap of an orbit is no circling
const rounds = (p, lap) => (p.b - p.a < 0.98 * lap ? "Coasts round" : "Circles");
function what(p) {
  if (p.game) return whatGame(p);
  const l = p.r.l,
    X = l.X,
    Y = l.Y,
    r = p.r;
  if (p.k == "in" && r.way) return `Flies round ${the(l.c.k2)} to ${the(Y.b)}`;
  if (p.k == "in" && p.way) return `Falls towards ${the(p.way.b)}${p.way.M ? ", to " + the(p.way.M) : ""}`;
  if (p.k == "in") return `Falls towards ${the(l.c.k2)} and passes ${the(Y.b)}`;
  if (p.k == "out") return `${p.way.M ? `Leaves ${the(p.way.M)} and flies` : "Flies"} out of ${the(p.way.b)}'s space`;
  if (p.k == "trip" && (r.way || l.in || r.edge)) return `Flies ${l.from ? "on " : ""}from ${the(l.c.k1 || X.b)} to ${the(l.c.k2 || Y.b)}`;
  if (p.k == "trip" && l.tour) return `Flies ${l.from ? "on " : ""}from ${the(X.b)} to ${the(l.c.k2)}`;
  if (p.k == "trip" && l.from) return `Flies on from ${the(l.from)} to a low orbit round ${the(Y.b)}`;
  if (p.k == "past") return `Passes ${list(passed(l).map(the))}`;
  return {
    load: X.own ? "Docked at the mother ship" : `${X.g ? "On the ground" : "Docked"} at ${nm(X)}${loop() ? "" : ", loading and unloading"}`,
    wait: `${X.g ? "Waits on the ground" : "Waits docked"} at ${nm(X)}`,
    up: `Takes off from ${nm(X)}`,
    circ: r.at ? `${rounds(p, r.Tp)} ${the(X.b)}` : `Circles ${the(X.b)}, ${longLap(p) ? "one long lap" : `${r.n} lap${r.n > 1 ? "s" : ""}`} of ${dur(r.Tp)}`,
    off: `Waits far out from ${the((l.c && l.c.k1) || X.b)}`,
    trip:
      l.kind == "hop"
        ? `Flies to ${nm(Y)}`
        : l.kind == "cross"
          ? `Flies from ${the(X.b)} to ${the(Y.b)}`
          : `Flies ${Y.g ? "down" : X.g || Y.o.r > X.o.r * 1.0001 ? "up" : Y.o.r < X.o.r * 0.9999 ? "down" : "across"} to ${nm(Y)}`,
    circ2: r.at2
      ? `${rounds(p, r.Tb)} ${the(Y.b)}`
      : r.hold
        ? `Hangs still at the edge of ${the(l.c.k2 || Y.b)}'s space`
        : `Circles ${the(Y.b)}, ${r.nb} lap${r.nb > 1 ? "s" : ""} of ${dur(r.Tb)}`,
    down: `Lands at ${nm(Y)}`,
  }[p.k];
}
// ---- where things are
const bang = (k, u) => O[k].l0 + (TAU * u) / O[k].T,
  rotv = (p, a) => [p[0] * Math.cos(a) - p[1] * Math.sin(a), p[0] * Math.sin(a) + p[1] * Math.cos(a)];
const grd = (s) => O[s.b].R * Math.cos(s.lat * RAD),
  spot = (o, u) => pol(o.g ? O[o.b].R * Math.cos(o.lat * RAD) : o.r, R.ang(o, u));
const frameOf = (p) =>
  p.game ? p.game.b :
  p.way ? p.way.b :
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
  if (p.game) return onGame(p, u);
  const r = p.r,
    l = r.l,
    Y = l.Y;
  if (p.way) {
    const { ring, back, at } = p.way,
      t = back * (u - at);
    // at the lowest point of its way: part of a lap in the low orbit, between there and the ground
    return ring && ring.dir * t < 0 ? pol(ring.r, p.way.w + t * ring.w) : onPass(p.way, t);
  }
  if (p.k == "past") return onPass(r.near, u - r.E);
  if (p.k == "in") return beside(p, u, r.way ? (t) => onPass(r.way, t - r.way.at) : (t) => comesIn(l.in, p.b - t, bang(Y.b, p.b), O[l.c.k2].mu));
  if (p.k == "trip" && r.path) return r.path(u);
  if (p.k == "trip" && l.from && l.kind == "cross") return beside(p, u, (t) => onWay(p, t));
  return onWay(p, u);
}
// where the ship is in the parts that every trip has
function onWay(p, u) {
  const r = p.r,
    l = r.l,
    X = l.X,
    Y = l.Y,
    // a trip whose ends are drawn in the space of a body still flies its whole path at its own times
    [a0, b0] = p.whole ? p.whole.map((x, i) => x + p.late[i]) : [p.a, p.b],
    f = Math.min(1, Math.max(0, (u - a0) / (b0 - a0)));
  if (p.k == "load" || p.k == "wait") return spot(X.o, u);
  if (p.k == "off") return null;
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
    was = r.miss != null, // a launch of today's game
    off = r.miss >= 1e9,
    Gt = off ? l.G0 : r.G + (p.late ? p.late[0] : 0),
    Et = off ? l.E0 : r.E + (p.late ? p.late[1] : 0),
    g2 = c.k2 ? bang(c.k2, Et) : R.ang(Y.o, off ? l.e0 : r.dock) - Y.sd,
    a1 = c.k1 ? bang(c.k1, Gt) : r.at ? r.at(Gt) : R.ang(X.o, off ? l.s0 : r.L) + X.sw,
    // today's ship to its own moon meets the moon, but may have started beside its station: then the path starts there too
    g1 = was && own(l) && c.k2 && !off && Math.abs(near(g2 - a1 - Math.PI, TAU)) > 0.2 ? g2 - Math.PI : a1,
    sw = c.turn || r.aim || (was && own(l) && c.k2) ? mod(g2 - g1, TAU) : Math.PI;
  const e = Math.abs(c.r1 - c.r2) / (c.r1 + c.r2),
    out = c.r1 < c.r2,
    Ek = kepE(Math.PI * f + (out ? 0 : Math.PI), e),
    nu = 2 * Math.atan2(Math.sqrt(1 + e) * Math.sin(Ek / 2), Math.sqrt(1 - e) * Math.cos(Ek / 2)),
    w = f >= 1 ? Math.PI : mod(nu - (out ? 0 : Math.PI), TAU) || 0;
  return pol(((c.r1 + c.r2) / 2) * (1 - e * Math.cos(Ek)), g1 + (w * sw) / Math.PI);
}
// ---- the ways past and to a moon, inside the space of its planet
// A path that is aimed at the middle of a moon it only passes: moved over there, so that it goes by at a distance that can be seen.
// Where the ship stays at the last moon, it ends there.
function beside(p, u, at) {
  if (!p.off) {
    const l = p.r.l,
      end = p.r.way && l.Y.b,
      by = p.r.way ? l.tour.M : [l.from || l.Y.b],
      m = p.r.way ? reach(p) : 2.6 * O[by[0]].a,
      N = 400;
    p.off = by.map((n) => {
      const rel = (t) => {
        const s = at(t),
          g = pol(O[n].a, bang(n, t));
        return [s[0] - g[0], s[1] - g[1]];
      };
      let t = p.b,
        d = Infinity;
      if (n != end)
        for (let i = 0; i <= N; i++) {
          const z = p.a + ((p.b - p.a) * i) / N,
            q = Math.hypot(...rel(z));
          if (q < d) [d, t] = [q, z];
        }
      for (let h = (p.b - p.a) / N; n != end && h > 1; h /= 2)
        for (const z of [t - h, t + h]) if (z >= p.a && z <= p.b && Math.hypot(...rel(z)) < Math.hypot(...rel(t))) t = z;
      const h = Math.min(60, (p.b - p.a) / N),
        a = rel(Math.max(p.a, t - h)),
        b = rel(Math.min(p.b, t + h)),
        v = Math.hypot(b[0] - a[0], b[1] - a[1]) / (Math.min(p.b, t + h) - Math.max(p.a, t - h)),
        o = rel(t),
        far = O[n].R + 0.05 * m,
        c = bang(n, t);
      // by the side of the moon that looks at the planet; to the last moon: all the way
      return n == end ? { t, w: (2 * far) / v, x: -o[0], y: -o[1] } : { t, w: (1.5 * far) / v, x: -far * Math.cos(c) - o[0], y: -far * Math.sin(c) - o[1] };
    });
  }
  const s = at(u);
  for (const { t, w, x, y } of p.off) {
    const k = Math.exp(-(((u - t) / w) ** 2));
    s[0] += k * x;
    s[1] += k * y;
  }
  return s;
}
// The way between the edge of a planet's space and a moon of it, for a trip that starts or ends at that moon: the one path round the
// planet that comes from the side and with the speed that the trip has there, and meets the moon where it is. On the way out the
// same, flown backwards. phi: the way it flies far out, v: the speed there; T: the moon's direction then, at the distance r.
function arrive(b, v, phi, T, r, back) {
  const { mu, R: rad, atm } = O[b],
    a = mu / (v * v),
    way = (s) => {
      const f = mod(s * (T - phi - Math.PI), TAU),
        k = mu * (1 - Math.cos(f)),
        h = (2 * k) / (Math.sqrt((v * Math.sin(f)) ** 2 + (4 * k) / r) - v * Math.sin(f)),
        e = Math.hypot(1, (h * v) / mu),
        n = Math.acos(-1 / e);
      return { e, a, s, mu, w: phi + Math.PI + s * n, after: f > n, low: f > n ? a * (e - 1) : r };
    },
    // the way round that the moons go, unless that goes through the planet
    [p, q] = [way(back), way(-back)];
  return p.low > 1.05 * (rad + atm) || p.low >= q.low ? p : q;
}
function edges(Q) {
  for (const r of Q) {
    const ph = [];
    for (const [i, p] of r.ph.entries()) {
      const z = p.r,
        l = z.l,
        c = l.c;
      if (p.k != "trip" || l.kind != "cross" || z.path || l.from || l.in) {
        ph.push(p);
        continue;
      }
      // how fast the ship goes at a moment, seen from the body k; at: where it is
      const from = (k, at, u, h) => {
        const [s, q, g, m] = [at(u), at(u + h), pol(O[k].a, bang(k, u)), pol(O[k].a, bang(k, u + h))];
        return [q[0] - s[0] - m[0] + g[0], q[1] - s[1] - m[1] + g[1]].map((x) => x / h);
      };
      // The way inside the space of the body k, from its edge to the moment u (dir -1), or from u to the edge (dir 1). The ship crosses the edge some
      // time before or after u: the direction it has then, v(when), is the one that counts.
      const cross = (dir, u, most, v, one) => {
        let way = null;
        for (let n = 0; n < 6; n++) {
          way = one(v(u + dir * (way ? way.T : 0)));
          if (way.T >= most) return null;
        }
        return way;
      };
      // Straight from the ground, or down to it: the way near the body goes on in the direction that the path has at the edge, but for the corner that
      // is told (cornerOut, corner). Between its lowest point and the climb, or the way down, lies the part of a lap that is left.
      const straight = (k, e, dir, u, [x, y]) => {
        const mu = O[k].mu,
          a = mu / (x * x + y * y),
          ec = 1 + e.o.r / a,
          turn = Math.acos(-1 / ec),
          to = Math.atan2(y, x),
          w = dir > 0 ? to - turn + (z.out || 0) * RAD : to + turn - Math.PI + (z.bend || 0) * RAD,
          // the top of the climb, or where the way down begins
          at = ship(r.ph[i - dir], u),
          speed = Math.sqrt(mu / e.o.r ** 3),
          wait = mod(dir * (w - Math.atan2(at[1], at[0])), TAU) / speed,
          way = { b: k, a, e: ec, s: 1, mu, w, far: Math.min(O[k].soi, 12 * e.o.r), back: 1, at: u + dir * wait, ring: { dir, r: e.o.r, w: speed }, wait };
        return { ...way, T: hyp(way, mu, way.far) + wait };
      };
      const trip = { ...p, whole: [p.a, p.b], late: [0, 0] };
      const cut = (k, C, dir) => {
        const [e, orbit] = dir > 0 ? [l.X, z.at || z.n] : [l.Y, z.at2 || z.nb],
          direct = e.g && !orbit && e.b != DOT;
        if (!k || (!C.length && (!direct || !c.turn))) return [];
        const u = dir > 0 ? p.a : p.b,
          h = (p.b - p.a) * 1e-4,
          v = (t) => from(k, (x) => ship(trip, x), t, dir * h);
        if (!C.length) {
          // The trip is at the body as early, or as late, as the part of a lap takes. Where the body goes a good way round meanwhile, as the small moons of
          // Sarnus do, its own space is left out.
          for (let n = 0; ; n++) {
            const way = cross(dir, u, 0.4 * (p.b - p.a), v, (v) => straight(k, e, dir, u, v));
            if (!way || way.wait > 0.1 * O[k].T) {
              trip.late[dir > 0 ? 0 : 1] = 0;
              return [];
            }
            if (n == 3) return [way];
            trip.late[dir > 0 ? 0 : 1] = dir * way.wait;
          }
        }
        const M = outer(C).m,
          far = Math.min(O[k].soi, 4 * O[M].a);
        let way = null,
          low = null;
        // to the moon itself, or, where the way goes on in the moon's own space, to be there as early as the part of a lap in its low orbit takes
        for (let n = 0; n < 4; n++) {
          const on = low ? low.wait : 0,
            meets = u + dir * on;
          way = cross(dir, u, 0.4 * (p.b - p.a), v, (v) => {
            // seen from the moon outwards in both cases, so that the way in is the way out flown backwards
            const w = arrive(k, Math.hypot(...v), Math.atan2(v[1], v[0]) + (dir > 0 ? Math.PI : 0), bang(M, meets), O[M].a, -dir),
              t = hyp(w, w.mu, O[M].a) * (w.after ? 1 : -1);
            return { ...w, b: k, M, far, back: -dir, at: meets + dir * t, T: hyp(w, w.mu, far) + t + on };
          });
          if (!way || !direct || e.b != M || n == 3) break; // the last one is for the part of a lap that is flown
          low = cross(dir, u, 0.8 * way.T, (t) => from(M, (x) => onPass(way, way.back * (x - way.at)), t, dir), (v) => straight(M, e, dir, u, v));
          if (!low) break;
        }
        if (!way) return [];
        return low ? [{ ...way, then: true }, low] : [way];
      };
      const out = cut(c.k1, c.C1, 1),
        into = cut(c.k2, c.C2, -1),
        a = p.a + (out.length && out[0].T),
        b = p.b - (into.length && into[0].T);
      out.reverse().forEach((way, n) => ph.push({ ...p, k: "out", a: n ? p.a + out[0].T : p.a, b: p.a + way.T, way }));
      ph.push({ ...trip, a, b });
      into.forEach((way, n) => ph.push({ ...p, k: "in", a: p.b - way.T, b: into[n + 1] ? p.b - into[n + 1].T : p.b, way }));
      z.edge = out.length + into.length > 0;
    }
    r.ph = ph;
  }
  return Q;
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
    if (q[sel] && T >= q[sel].L - 1 && T <= q[sel].end) return sel;
    let i = q.findIndex((r) => T <= r.end);
    if (i < 0) i = q.length - 1;
    return i;
  },
  phase = (r, u) => r.ph.find((p) => u <= p.b) || r.ph[r.ph.length - 1];
// ---- the drawing
const bodiesIn = () => {
  const s = new Set();
  if (real()) {
    for (const r of K()) for (const p of r.ph) for (let b = p.game.b; b; b = O[b].par) s.add(b);
    return NAMES.filter((n) => s.has(n));
  }
  R.P.forEach((p) => s.add(p.b));
  R.legs.forEach((l) => l.kind == "cross" && s.add(l.c.anc) && [l.c.k1, l.c.k2, ...[...l.c.C1, ...l.c.C2].map((q) => q.m)].forEach((k) => k && s.add(k)));
  R.P.forEach((p) => p.past && s.add(p.past));
  R.legs.forEach((l) => l.tour && [...l.tour.q, ...(l.tour.M || []), ...(l.tour.by || [])].forEach((b) => s.add(b)));
  return [...NAMES, DOT].filter((n) => s.has(n));
};
function draw() {
  if (window.RT && window.RT.blind) return; // a check that only wants the time that Play shows
  const q = K(),
    id = "rorb";
  if (!q.length) {
    E(id).innerHTML = '<text x="280" y="250" text-anchor="middle">No flight to show</text>';
    return;
  }
  const i = run(),
    r = q[i],
    p = T < r.L ? null : phase(r, T),
    p1 = p || r.ph[0],
    b = vw == "auto" ? frameOf(p1) : vw,
    l = p1.r.l,
    W = 560,
    H = 520,
    stops = real() ? real().stops : R.ob,
    where = real() ? truly : (n, u) => pol(O[n].a, bang(n, u));
  // what has to fit
  let m = O[b].R;
  const auto = vw == "auto";
  if (auto) {
    m = reach(p1, r, T);
  } else {
    stops.forEach((o) => {
      if (o.b == b) m = Math.max(m, o.r);
    });
    bodiesIn().forEach((n) => {
      if (O[n].par == b) m = Math.max(m, real() ? widest(n) : O[n].a);
    });
  }
  const k = (H / 2 - 34) / m,
    cx = W / 2,
    cy = H / 2,
    pr = (v) => [cx + k * v[0], cy - k * v[1]],
    far = 290 / k;
  let s = `<text x="4" y="18" class="hd">Around ${the(b)}</text><circle cx="${cx}" cy="${cy}" r="${Math.max(O[b].par ? 4 : 6, k * O[b].R)}" fill="${O[b].col}"/>`,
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
    if (z[0] < 6 || z[0] > W - 6 || z[1] < 6 || z[1] > H - 6) return "";
    return `<g transform="translate(${z[0].toFixed(1)} ${z[1].toFixed(1)})"><circle r="${rr}" fill="${cl}" stroke="var(--bg)" stroke-width="2"/><text y="${dy}" text-anchor="middle" class="tg">${t}</text></g>`;
  };
  for (const n of bodiesIn())
    if (O[n].par == b && O[n].a < far * 1.02) {
      const path = real() && Array.from({ length: 121 }, (_, j) => truly(n, T + (O[n].T * j) / 120));
      s += path
        ? `<path d="${D(path)}" fill="none" stroke="var(--soft)" stroke-width="1.3" opacity=".7"/>`
        : `<circle cx="${cx}" cy="${cy}" r="${k * O[n].a}" fill="none" stroke="var(--soft)" stroke-width="1.3" opacity=".7"/>`;
      top += mark(where(n, T), O[n].col, n, k * O[n].a > 30 ? 7 : 4.5, -13);
    }
  stops.forEach((o) => {
    if (o.b != b || !o.no) return;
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
    if (frameOf(z) != b || (z.game && !r.drawn) || z.k == "load" || z.k == "wait" || z.k == "off" || (z.r.hold && z.k == "circ2")) continue;
    const lap = z.k == "circ" ? z.r.Tp : z.k == "circ2" ? z.r.Tb : z.b - z.a,
      N = z.k == "up" || z.k == "down" ? 24 : z.k == "in" || z.k == "out" || z.k == "past" ? 240 : 90,
      at = [];
    if (z.game) at.push(...wayOf(z, z.b));
    else for (let j = 0; j <= N; j++) at.push(ship(z, z.a + lap * even(z, j / N)));
    const now = z === p;
    s += `<path d="${D(at)}" class="${now ? "cir" : "plan"}" ${now ? "" : 'opacity=".75"'}/>`;
    // how far it is on that way, when it flies it once
    if (now && !doing(r).kinds.some(([k, a, b]) => k == "o" && a < z.b - 1 && b > z.a + 1)) {
      const f = (T - z.a) / (z.b - z.a),
        d = [];
      if (z.game) d.push(...wayOf(z, T));
      else for (let j = 0; j <= N; j++) {
        const u = even(z, j / N);
        if (u < f) d.push(ship(z, z.a + (z.b - z.a) * u));
      }
      if (ship(z, T)) d.push(ship(z, T));
      s += `<path d="${D(d)}" class="cir" style="stroke-width:5"/>`;
    }
  }
  s += top;
  q.forEach((w, j) => {
    if (j != i && !(T >= w.L && T <= w.end)) return;
    const y = j == i ? p1 : phase(w, T),
      at = j == i && !p ? spot(w.o[0].l.X.o, T) : null,
      f = frameOf(y);
    let v = null,
      out = "";
    // a ship of today's game that hangs at the edge of the body's space is far outside this picture: it stands in the corner, with that said
    if (f == b && y.k == "circ2" && y.r.hold) [v, out] = [[-210 / k, 195 / k], ", far out"];
    else if (at && f == b) v = at;
    else if (f == b) v = ship(y, T);
    else {
      const c = inside(f, b);
      if (c) v = where(c, T);
    }
    if (v) s += mark(v, "var(--ship)", (q.length > 1 ? copy1() + (j + 1) : copy1().trim()) + out, j == i ? 6 : 4.5, innerWidth <= 640 ? 28 : 20);
  });
  E(id).innerHTML = s;
}
// ---- timelines
function bars(Q, y, h, X, end) {
  let d = { w: "", o: "", c: "", x: "", e: "", s: "" },
    ln = [];
  // a flight that is short beside the chart still has to be seen, and the time between two of them too
  const seen = Q.filter((r) => r.L <= end),
    least = seen.length > 1 ? Math.min(3, Math.max(0.6, (0.6 * (X(seen[seen.length - 1].L) - X(seen[0].L))) / (seen.length - 1))) : 3;
  for (const r of Q) {
    if (r.L > end) break;
    let j = ln.findIndex((e) => e <= r.L + 1);
    if (j < 0) j = ln.length;
    ln[j] = r.end;
    r.lane = j;
  }
  const hh = h / Math.max(1, ln.length);
  for (const r of Q) {
    if (r.L > end) break;
    const y0 = y + r.lane * hh,
      y1 = y0 + Math.max(2, hh - (ln.length > 1 ? 2 : 0));
    const bad = r.o.some((z) => z.miss || z.miss0),
      wide = X(r.end) - X(r.L),
      box = (k, a, b) => void (d[bad && "eco".includes(k) ? "x" : k] += `M${a.toFixed(1)} ${y0.toFixed(1)}H${b.toFixed(1)}V${y1.toFixed(1)}H${a.toFixed(1)}Z`);
    if (wide < least) {
      box("c", X(r.L), X(r.L) + least);
      continue;
    }
    const { kinds } = doing(r),
      burns = [...doing(r).burns];
    // a climb or a landing is seen like a burn, however short it is beside the flight; one that takes long enough keeps its own width
    let up = true;
    for (const [k, a, b] of kinds) {
      const short = k == "e" && wide > ROOM && !bad && X(b) - X(a) < BURN;
      if (short && a <= end) burns.push([up ? a : b, up ? 1 : -1]);
      else if (a <= end && X(b) - X(a) >= 0.1) box(k, X(a), X(b));
      up = "sw".includes(k);
    }
    if (wide > ROOM && !bad)
      for (const [u, way] of burns)
        if (u <= end) {
          const x = way > 0 ? Math.min(X(u), X(r.end) - BURN) : Math.max(X(u) - BURN, X(r.L));
          box("e", x, x + BURN);
        }
  }
  return { lanes: ln.length, s: Object.keys(FI).map((k) => `<path d="${d[k]}" ${FI[k]}/>`).join("") };
}
let ENDS = {},
  ROWS = []; // the rows of the chart: whose they are, their ships with their lanes, and the time at a place on them
// A route counts deliveries. A loop delivers nothing, so there it is the launches.
const when = (r) => (loop() ? r.L : r.got || r.end),
  cad = (Q) => (Q.c !== undefined ? Q.c : Q.length > 1 ? (when(Q[Q.length - 1]) - when(Q[0])) / (Q.length - 1) : null);
const gaps = (Q) => Q.slice(1).map((r, i) => when(r) - when(Q[i]));
const noToday = () => (RU.game ? !RU.game.Q : notToday(R)),
  whyNot = () => (RU.game ? RU.game.no : find(same2) ? "Not worked out for this example" : `Not worked out for a ${loop() ? "looped mission" : "route"} of this kind`),
  // when the recorded flight ended: the game's test flight of an example was flown at another time than the one of the page
  startOf = (m) => (m == "old" && RU.game && RU.game.T0) || RU.T0;
function lines() {
  const W = E("rtl").clientWidth || 1160,
    sm = W < 700,
    rowsH = sm ? 66 : 48,
    x0 = sm ? 0 : 130,
    x1 = W - (sm ? 0 : 190),
    scale = (end, t0) => (u) => x0 + (x1 - x0) * Math.min(1, Math.max(0, (u - t0) / (end - t0))),
    X = scale(END, T0);
  let s = "",
    y = sm ? 20 : 4,
    own = 0;
  ROWS = [];
  MO.forEach(([m, n], k) => {
    const Q = RU[m] || [],
      c = cad(RU[m + "N"] || Q),
      // the first of today's flights ends after the end of the chart: that row gets a scale of its own
      t0 = startOf(m),
      long = m != mo && Q.length && Q[0].end - t0 > END - T0,
      end = long ? t0 + (Q[Math.min(2, Q.length - 1)].end - t0) * 1.02 : t0 + END - T0;
    if (long) {
      // it comes last, under the scale of the chart
      y += sm ? 2 : 6;
      s += axis(x0, x1, y - (sm ? 22 : 10), END - T0, sm ? 4 : 8, 14);
      own = y - (sm ? 22 : 10);
      y += sm ? 26 : 26;
    }
    s += `<rect x="${x0}" y="${y}" width="${x1 - x0}" height="36" fill="var(--sea)" opacity=".45"/>`;
    const b = bars(Q, y, 36, scale(end, t0), end);
    ROWS.push({ m, y, Q, h: 36 / Math.max(1, b.lanes), lane: Q.map((r) => r.lane), X: scale(end, t0), t: (x) => t0 + Math.max(0, Math.min(1, (x - x0) / (x1 - x0))) * (end - t0) });
    s +=
      b.s +
      `<text x="0" y="${sm ? y - 5 : y + 24}" style="font-size:${sm ? 14 : 15.5}px;font-weight:800">${n}</text>${m == "old" && Q.length && !RU.game ? `<text x="${sm ? 104 : 0}" y="${sm ? y - 5 : y + 40}" style="font-size:13px;fill:var(--soft)">an estimate</text>` : ""}<text x="${W}" y="${sm ? y - 5 : y + 24}" text-anchor="end" style="font-size:15px;font-weight:800">${c ? "every " + dur(c) : Q.length ? "once" : noToday() ? "" : "never"}</text>`;
    if (!Q.length)
      s += `<text x="${x0 + 10}" y="${y + 23}">${m == "old" && noToday() ? whyNot() : "No fitting launch in 4,096 days"}</text>`;
    if (long) {
      s += axis(x0, x1, y + 38, end - t0, sm ? 4 : 8, 14);
      s += `<text x="0" y="${y + (sm ? 76 : 42)}" style="font-size:13px;fill:var(--soft)">longer time scale</text>`;
      y += sm ? 82 : 66;
    } else y += rowsH;
  });
  if (!own) {
    y += sm ? -18 : -4;
    s += axis(x0, x1, y, END - T0, sm ? 4 : 8, 14);
    own = y;
    y += 30;
  }
  s += `<g id="rph"><path d="M0 0V${own}" stroke="var(--ink)" stroke-width="2.5"/></g>`;
  E("rtl").setAttribute("viewBox", `0 0 ${W} ${y}`);
  E("rtl").innerHTML = s;
  DR = X;
}
let ri = -1;
function one() {
  const Q = K();
  if (!Q.length) {
    E("rone").innerHTML = "";
    E("rtab").innerHTML = "";
    E("ronet").textContent = E("rsh").innerHTML = "";
    return;
  }
  const i = run(),
    r = Q[i],
    W = E("rone").clientWidth || 1160;
  ri = i;
  const X = (u) => (W * (u - r.L)) / (r.end - r.L);
  let s = bars([r], 0, 40, X, r.end).s;
  E("rone").setAttribute("viewBox", `0 0 ${W} 46`);
  E("rone").innerHTML = s + `<g id="rp1"><path d="M0 0V46" stroke="var(--ink)" stroke-width="2.5"/></g>`;
  E("ronet").textContent = `${copy1()}${i + 1}: ${dur(r.end - r.L)} from start to end${r.drawn === false ? `. Only ${copy1().toLowerCase()}1 is on the map` : ""}`;
  ships(i);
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
          ms = p.game
            ? missGame(p) && `<br><b>${missGame(p)}</b>`
            : mo == "old" && k && z.miss
              ? `<br><b>${z.miss >= 1e9 ? `${The(z.l.c.k2 || z.l.c.k1 || z.l.Y.b)} is somewhere else` : `${cap(nm(z.l.Y))} is ${km(Math.round(z.miss / 1e3))} away`}</b>`
              : mo == "old" && z.miss0 && (!j || r.ph[j - 1].r !== z)
                ? `<br><b>${cap(nm(z.l.X))} is ${km(Math.round(z.miss0 / 1e3))} away</b>`
                : "";
        return `<tr data-j="${j}"><td class="l"><button type="button" class="ln">${what(p)}</button>${w ? `<br><small>${w}</small>` : ""}${ms}</td><td>${ck(p.a - T0)}</td><td>${dur(p.b - p.a)}</td></tr>`;
      })
      .join("") +
    "</tbody>";
}
// buttons to look at one ship, six at a time
const SIX = 6;
function ships(i) {
  const n = K().length,
    a = Math.floor(i / SIX) * SIX,
    b = (j, t, on) => `<button type="button" data-j="${j}"${on == null ? "" : ` aria-pressed="${on}"`}>${t}</button>`;
  E("rsh").innerHTML =
    n < 2
      ? ""
      : (a ? b(a - 1, "Earlier") : "") +
        K().slice(a, a + SIX).map((_, z) => b(a + z, copy1() + (a + z + 1), a + z == i)).join("") +
        (a + SIX < n ? b(a + SIX, "Later") : "");
}
function pick1(j, t) {
  stopR();
  sel = j;
  T = t == null ? K()[j].L + 1 : t;
  tickR();
}
E("rsh").onclick = (e) => {
  const b = e.target.closest("button");
  if (!b) return;
  const j = +b.dataset.j;
  pick1(j);
  const q = E("rsh").querySelector(`[data-j="${j}"]`);
  q && q.focus();
};
function how() {
  const names = (t) => t.replace(/stop (\d+)/g, (z, n) => nm(R.P.find((p) => p.o.no == n) || {}) || z);
  E("rhow").innerHTML =
    `<thead><tr><th>Trip</th>${loop() ? "" : "<th>Today's game</th>"}<th>Ideal</th>${loop() ? "" : "<th>State</th>"}</tr></thead><tbody>` +
    methods(R)
      .map((m) => (RU.game && RU.game.Q ? { ...m, ...asPlayed(m) } : m))
      .map(
        (m) =>
          `<tr><td><b>${cap(nm(m.l.X))} to ${nm(m.l.Y)}</b></td>${loop() ? "" : `<td>${names(m.old)}</td>`}<td>${names(m.plan)}</td>${loop() ? "" : `<td>${m.st}</td>`}</tr>`,
      )
      .join("") +
    "</tbody>";
}
// ---- one sentence that says why the time between two deliveries is what it is. For the ideal rules it only puts into words what reason()
// in route.js says, so it cannot differ from the rules.
// what lines up on trip l, in words. by: the places and bodies, as reason() gives them
const placeName = (q) => (typeof q == "string" ? the(q) : nm(q));
function lineUp(l, by) {
  const [a, b] = by.map(placeName);
  if (l.kind == "same" && !b) return `${cap(a)} stands right for a ship in the low orbit`;
  if (l.kind == "same" && l.X.g) return `${cap(b)} passes over ${a}`;
  if (l.kind == "same" && l.Y.g) return `${cap(a)} passes the place where the way down to ${b} begins`;
  if (b && l.c.still) return `${cap(a)} and ${b} always stand in the same position to each other, so a ${loop() ? "copy" : "ship"} can leave on every lap round ${a},`;
  return b ? `${cap(a)} and ${b} line up` : `${cap(a)} is in the right place`;
}
// the sentence about the ships that are under way at once, or nothing when it is one at a time. Where all of Q are, there are more than Q shows
function atOnce(Q, flight, gap) {
  const n = Math.max(...Q.map((r, i) => 1 + Q.slice(Math.max(0, i - 40), i).filter((z) => z.end > r.L + 1).length)),
    all = n == Q.length ? Math.max(n, Math.ceil(flight / gap)) : n;
  return n > 1 ? ` One flight takes ${dur(flight)}, so up to ${all} ${loop() ? "copies" : "ships"} are under way at once.` : "";
}
const nth = (n) => (n == 2 ? "second" : n == 3 ? "third" : n + (n % 100 > 10 && n % 100 < 14 ? "th" : ["th", "st", "nd", "rd"][n % 10] || "th"));
function whyBetween(R, Q, old) {
  return Q.length < 2 ? "" : whyOften(R, Q, old) + whyLate(R, Q, old);
}
// why the first launch is more than a year away
function whyLate(R, Q, old) {
  const s = Q[0].L - R.end0,
    one = loop() ? "copy" : "ship";
  if (s < KY) return "";
  const w = old ? null : reason(R, Q);
  if (w && (w.rare || !(w.beat > KY || R.legs[w.trip].tour))) return ` The first ${one} leaves ${dur(s)} after your flight.`;
  return ` The first ${one} leaves ${dur(s)} after your flight, ${w && R.legs.slice(0, w.trip).some(windowed) ? `to be at ${nm(R.P[w.trip])} when` : "when"} that happens again.`;
}
function whyOften(R, Q, old) {
  const c = cad(Q),
    tot = Q.reduce((a, r) => a + r.end - r.L, 0) / Q.length,
    more = atOnce(Q, tot, c),
    one = loop() ? "copy" : "ship";
  if (old) return whyOld(R, c, tot, more);
  const w = reason(R, Q),
    l = R.legs[w.trip],
    T = l && l.tour;
  if (T) {
    const g = gaps(Q),
      q = T.q.map(the);
    return (
      (T.M
        ? `${The(q[0])} and ${q[1]} line up every ${dur(l.c.P)}, but only some of those windows reach ${list(T.M.map(the))} from nearly the same side.`
        : `${list(q.map((b, i) => (i ? b : cap(b))))} line up closely enough ${Math.max(...g) > 1.5 * Math.min(...g) ? "only now and then" : "every " + dur(c)}.`) +
      (T.L.some((w) => w.c > 10 || w.p > 1000) ? " When they do not within 20 years, the best launch of those years is flown." : "") +
      more
    );
  }
  if (!w.between.length) return `A ${one} can leave at any time.${more || ` One flight takes ${dur(tot)}, and the next ${one} leaves when it is done.`}`;
  const say = lineUp(l, w.between);
  if (w.beat > RARE())
    return (
      `${say} only every ${dur(w.beat)}. ` +
      (w.rare ? `A ${one} that would wait longer than ${YEARS() / HY} years${larger() ? " of Kerbin" : ""} flies the best path of those years.${more || (loop() ? "" : ` One ship at a time, and a flight takes ${dur(tot)}.`)}` : `One ${one} flies each time.${more}`)
    );
  const k = c / w.beat,
    also = w.also.length ? ` ${cap(list(w.also.map(placeName)))} ${w.also.length > 1 ? "have" : "has"} to be in the right place too.` : "",
    start = `${say} every ${dur(w.beat)}.${also}`;
  if (R.nth > 1) return `${start} One flight takes ${dur(tot)}. At most ${MOST} ${loop() ? "copies" : "ships"} are under way at once, so only every ${nth(Math.max(R.nth, Math.round(k)))} time is used.`;
  if (more) return start + (k < 0.7 ? " Several launches fit around each of these moments." : "") + more;
  if (k > 3.5) return `${start} One flight takes ${dur(tot)}, and the next ${one} leaves as soon as it can after that.`;
  if (k > 1.5) return `${start} One flight takes ${dur(tot)}, so ${Math.abs(k - Math.round(k)) < 0.1 ? "every" : "about every"} ${nth(Math.round(k))} time is used.${!loop() && w.longer ? " One ship at a time." : ""}`;
  if (Math.abs(k - 1) < 0.06) return `${start} One ${one} flies each time.`;
  return k > 1
    ? `${start} With the ${dur(tot)} of a flight that makes ${dur(c)} on average.`
    : `${start} ${l.kind == "cross" && !on(l, "arr") && !on(l, "dep") ? "The path can be aimed a little" : "The ship can circle for the rest"}, so more launches fit.`;
}
// the same for today's game. c: the time between deliveries, tot: of one flight, more: the sentence about ships under way at once
function whyOld(R, c, tot, more) {
  if (oldLowOrbit(R)) return `The ship takes off at once and circles in the low orbit of your flight until the station is in place, so launches fit often. One flight takes ${dur(tot)}.`;
  if (oldMeeting(R))
    return `The whole flight is turned to where the moon is now. One flight takes ${dur(tot)}. ` +
      (c > 1.5 * tot ? "The next one leaves when a small burn on the way is enough to meet everything." : "The next one leaves soon after it.");
  const F = R.legs[R.cr],
    l0 = R.legs[0],
    pass = oldTurned(R),
    down = oldDown(R),
    ground = oldByGround(R),
    time = ground || down ? [ground || down, lineUp(l0, [R.P[0], R.P[1]])] : F && F.c.anc == "Sun" && F.c.turn ? [F.c.P, lineUp(F, [F.c.k1 || F.X, F.c.k2 || F.Y])] : pass ? [pass, lineUp({ kind: "same", X: R.P[0], Y: R.P[1] }, [R.P[0], R.P.find((p) => !p.g) || R.P[1]])] : null;
  if (time) {
    const k = c / time[0],
      start = `${time[1]} every ${dur(time[0])}.`,
      day = l0.X.g && F && l0.X.o.T;
    // a flight that lasts several windows and does not use them all (oldShips)
    if (R.fleet && R.fleet.every > 1) {
      const used = `only ${Math.abs(k - Math.round(k)) < 0.1 ? "every" : "about every"} ${nth(Math.round(k))} time is used`;
      return `${start} One flight takes ${dur(tot)}. At most ${MOST} ships are under way at once, so ${used}.`;
    }
    if (more) return start + more;
    // a launch day that is long beside the window (runsOld rounds to it)
    if (day > 0.1 * time[0] && Math.abs(k - Math.round(k)) > 0.06)
      return `${start} Today's game launches only after whole turns of ${the(l0.X.b)} (${dur(day)} each), so that makes ${dur(c)} on average.`;
    if (k > 1.5) return `${start} One flight takes ${dur(tot)}, so ${Math.abs(k - Math.round(k)) < 0.1 ? "every" : "about every"} ${nth(Math.round(k))} time is used.`;
    return start + (Math.abs(k - 1) < 0.06 ? ` One ${loop() ? "copy" : "ship"} flies each time.` : ` With the waits that makes ${dur(c)} on average.`);
  }
  if (!(R.cr < 0 && l0.kind == "same" && !l0.X.g && !l0.Y.g) && R.legs.some((l) => l.kind != "hop")) {
    // today every one of these has to be back where the recording had it (runsOld)
    const X = R.P[0],
      st = R.P.find((p, i) => i && !p.g && p.o != X.o),
      a = [
        ...(F ? [F.c.k1, F.c.k2].filter(Boolean).map(the) : []),
        ...(X.g || !F ? [nm(X)] : []),
        ...(st && !(F && st.b == X.b && !X.g) ? [nm(st)] : []),
        ...R.P.filter((p, i) => i && p.g && !(X.g && p.b == X.b) && !(F && locked(p.b))).map(nm),
      ];
    return a.length > 1
      ? `${cap(list([...new Set(a)]))} ${a.length > 2 ? "all" : "both"} have to be back at their recorded places at the same time.`
      : `${cap(a[0])} has to be back at its recorded place.`;
  }
  if (more) return more.trim();
  const idle = c - tot,
    ends = `it has ${R.P[R.P.length - 1].g ? "landed" : "docked"}`;
  return `One ${loop() ? "copy" : "ship"} at a time, and a flight takes ${dur(tot)}. The next one leaves ${idle > 0.08 * c ? `${dur(idle)} on average after ${ends}, when everything fits again.` : `when ${ends}.`}`;
}
// How much more a launch burns than the recorded flight to leave for its first planet, m/s. The path past other planets is another
// one in every launch, and no fuel is charged for that, so the page has to say it.
function burnMore(r) {
  const z = r.o[0],
    W = z.l.tour;
  if (!W) return 0;
  return toLeave(z.l, z.G, r.o[0].way ? r.o[0].way.at : z.E) - toLeave(z.l, W.rec[0], W.rec[1]);
}
// the burn that leaves the low orbit for the path from G to E, m/s
const toLeave = ({ c, X }, G, E) => burn(X.b, c.rA, arcOf(c, G, E).out[0], c.anc);
// the stops that the ships of today's game miss: always, or at least one of the ships
function missed(Q) {
  const m = new Set(),
    bad = (r) => r.o.some((z) => z.miss || z.miss0);
  for (const r of Q)
    for (const z of r.o) {
      if (z.miss0) m.add(nm(z.l.X));
      if (z.miss) m.add(nm(z.l.Y));
    }
  return { names: [...m], all: Q.every(bad) };
}
// one line under the ideal numbers: how today's game does on the same route. c: the time between deliveries of the ideal
function besideToday(c) {
  if (noToday()) return "";
  const Q = RU.old || [],
    d = cad(RU.oldN || Q),
    { names, all } = missed(Q),
    but = names.length ? `, but ${all ? "misses" : "some ships miss"} ${list(names)}` : "";
  if (!Q.length) return "Today's game finds no launch that fits.";
  if (c && !d) return `Today's game${RU.game ? "" : ", an estimate"}: only once${but}.`;
  if (d && c && Math.abs(d / c - 1) > 0.05) return `Today's game${RU.game ? "" : ", an estimate"}: every ${dur(d)}${but}.`;
  return `Today's game flies as often${RU.game ? "" : ", by an estimate"}${but}.`;
}
// For a route of one's own the game's launches are only estimated: beside them what it does with the example that goes the same way,
// from body to body, with the nearest heights.
function besideExample() {
  const way = (S) => S.map((s) => s.b + !!s.g + (s.past || "") + (s.tour || "")).join(),
    off = (S) => S.reduce((a, s, i) => a + (s.g ? 0 : Math.abs(Math.log(s.h / ST[i].h))), 0),
    [best] = NUM.map((e, i) => {
      const g = here(EXR[e]) && PLAYED[`${EXR[e][0]} | ${loop() ? "loop" : "route"}`],
        S = g && !g.refused && EXR[e][1]();
      return S && way(S) == way(ST) && { n: i + 1, Q: g.launches, off: off(S) };
    })
      .filter(Boolean)
      .sort((a, b) => a.off - b.off);
  return best
    ? `The nearest one that was played by the game's own code is ${ex(best.n, `${loop() ? "&loop" : ""}&today`)}, with other places or loiter orbits: every ${dur((best.Q[best.Q.length - 1][0] - best.Q[0][0]) / (best.Q.length - 1))}.`
    : "";
}
// and the other way round, under the numbers of the game. c: its time between deliveries
function besideIdeal(c) {
  const d = cad(RU.planN || RU.plan);
  return d && c ? (Math.abs(d / c - 1) > 0.05 ? `Ideal: every ${dur(d)}.` : "The Ideal flies as often.") : "";
}
// what the time between deliveries of the ideal rests on that is not decided yet
function restsOn(Q) {
  const turned = Q.some((r) => r.o.some(({ l, n, nb }) => !l.i && l.kind == "same" && !l.X.g && !l.Y.g && !n && !nb));
  return !loop() && turned ? "Rests on a proposal: the ship may also wait docked and turn the path." : "";
}
function nums() {
  const Q = K(),
    f = E("rfig");
  if (!Q.length) {
    f.innerHTML = "";
    E("rbad").innerHTML =
      mo == "old" && noToday()
        ? (RU.game ? "" : besideExample() + " ") + whyNot().replace(/\.$/, "") + ". Look at Ideal."
        : mo == "old" ? "Today no launch day fits: every place has to be right by itself." : "No launch found.";
    return;
  }
  const N = RU[mo + "N"] || Q,
    av = (g) => N.reduce((a, r) => a + g(r), 0) / N.length,
    // for how long it does the things of kinds.js, on average
    does = (...k) => av((r) => k.reduce((a, i) => a + sums(r)[i], 0)),
    fuel = N.map((r) => r.o.reduce((a, z) => a + z.x, 0)),
    x = fuel.reduce((a, v) => a + v, 0) / N.length,
    top = Math.max(...fuel),
    burns = mo == "plan" ? Math.max(0, ...N.map(burnMore)) : 0,
    plane = N.every((r) => r.o.every((z) => z.x < 0.05 || tilt(z.l))),
    c = cad(N),
    g = gaps(N),
    lo = Math.min(...g),
    hi = Math.max(...g),
    one = copy1().toLowerCase().trim(),
    G = real();
  f.innerHTML =
    `<div class="big"><b>${c ? dur(c) : "only once"}</b><span>between ${loop() ? "launches" : "deliveries"}, on average${c && hi > 1.5 * lo ? ` (from ${dur(lo)} to ${dur(hi)})` : ""}</span>${mo == "plan" ? `<em>${restsOn(N)}</em>` : ""}<p>${G ? whyGameFlies(G, N) : whyBetween(R, N, mo == "old")}</p>${
      G ? `${[besideIdeal(c), G.note].filter(Boolean).map((t) => `<p class="less">${t}</p>`).join("")}` : mo == "old" ? `<p class="less">${besideExample()}</p>` : [besideToday(c), noteOf()].filter(Boolean).map((t) => `<p class="less">${t}</p>`).join("")
    }</div>` +
    [
      [dur(av((r) => r.end - r.L)), `for one ${one}, from start to end`],
      [dur(does("e")), "of that is climbing and landing (burns on the way are short and not counted)"],
      [dur(does("c")), "is coasting"],
      [dur(does("o")), "is circling: whole laps"],
      [dur(does("s", "w")), "is at a stop, or waiting: docked, on the ground or far out"],
      ...(G
        ? [[dur(G.flown), loop() ? "took your flight, from start to end" : "took your flight, up to its last stop"]]
        : loop()
        ? []
        : burns >= 0.5
          ? [["up to " + ms(burns), "more than your flight to leave for " + the(R.legs.find((l) => l.tour).tour.q[1]) + ": the path is another one each time"]]
          : [[x >= 0.05 ? ms(x) : "none", `extra fuel per flight${x >= 0.05 && plane ? ", for the change of plane" : ""}${top > 1.2 * x && x >= 0.05 ? `, up to ${ms(top)}` : ""}`]]),
    ]
      .map(([b, s]) => `<div><b>${b}</b>${s}</div>`)
      .join("");
  let W = null,
    most = 3600;
  for (const r of Q)
    for (const [k, a, b] of doing(r).kinds)
      if ("ow".includes(k) && b - a > most) [W, most] = [r.ph.find((p) => p.b > a + 1), b - a];
  let s =
    W
      ? `Longest wait on any of these flights: ${dur(most)}. ${what(W)}${why2(W) ? ", " + why2(W) : ""}.`
      : "No long waits inside the flight.";
  if (mo == "old") {
    const { names } = missed(Q);
    if (names.length)
      s += ` The ship misses ${list(names)} in at least one flight${G ? "." : `, because ${Q.some((r) => r.near) ? "today's game finds no launch where everything fits, so it takes the closest one" : "today's game does not check it"}.`}`;
  }
  E("rbad").textContent = s;
}
// ---- compute
// The flights of a route under both ways of timing. planN, oldN: as many as the time between two deliveries is averaged over;
// T0: the end of the recorded flight, where the charts start; ENDS: where they end.
function workOut(R) {
  const n = edges(runsNew(R, 6)),
    o = notToday(R) ? [] : runsOld(R, 6),
    T0 = R.end0,
    L = (q) => (q.length ? q[Math.min(4, q.length - 1)].end : 0);
  let END = L(n) || L(o);
  if (o.length > 2 && o[2].end < T0 + 5 * (END - T0)) END = Math.max(END, o[2].end);
  END = T0 + (END - T0) * 1.02;
  const ENDS = { plan: END, old: o.length ? Math.max(END, T0 + (o[Math.min(2, o.length - 1)].end - T0) * 1.02) : END },
    fill = (q, f) => {
      for (let z = 0; z < 6 && q.length > 5 && q.length < 1500 && q[q.length - 1].end < ENDS.old; z++) {
        const n = q.length;
        q = f(R, Math.min(1500, Math.ceil((1.05 * n * (ENDS.old - T0)) / (q[n - 1].end - T0)) + 3));
        if (q.length <= n) break;
      }
      return q;
    },
    N = many(R);
  return {
    planN: N > 6 ? runsNew(R, N) : n,
    oldN: N > 6 && o.length ? runsOld(R, N) : o,
    plan: fill(n, (R, N) => edges(runsNew(R, N))),
    old: o.length ? fill(o, runsOld) : o,
    T0,
    ENDS,
  };
}
const route = (S, back) => {
  const R = build(S, back);
  if (!R) return null;
  setEnds(R, S);
  named(R);
  if (R.best) named(R.best);
  return R;
};
function solve() {
  try {
    R = route(ST, BK);
  } catch (e) {
    R = null;
  }
  RU = {};
  sel = null;
  stopR();
  if (R) {
    RU = workOut(R);
    ({ ENDS } = RU);
    const n = BK ? 0 : find(same2),
      G = (n && gameOf(EXR[NUM[n - 1]][0], loop() ? "loop" : "route", R.P)) || (!BK && tripHere(R.P));
    if (G) {
      RU.game = G;
      RU.old = G.Q || [];
      RU.oldN = G.N || RU.old;
      if (G.Q) ENDS.old = G.T0 + (Math.max(G.Q[Math.min(4, G.Q.length - 1)].end - G.T0, ENDS.plan - RU.T0) * 1.02);
    }
    T0 = startOf(mo);
    END = ENDS[mo];
  }
  T = K().length ? K()[0].L : T0;
  show();
  clearTimeout(solve.h);
  solve.h = setTimeout(() => {
    compare();
    if (toLink.on) toLink();
  }, 150);
}
// ---- the same rules for "Two stations in detail" (stations-view.js): a trip between two bodies is a route of two stops
{
  let two = null,
    W = null;
  const at = (c) => [OR(c.b1, c.h1), OR(c.b2, c.h2)];
  whole = (c) => {
    two = route(at(c));
    W = two ? workOut(two) : { plan: [], old: [], planN: [], T0: 0, ENDS: { plan: 1 } };
    const go = (r) => {
      const z = r.o[0],
        o = { n: z.n || 0, Tp: z.Tp, nb: z.nb || 0, Tb: z.Tb, x: z.x, ok: !z.miss && !z.miss0 };
      for (const k of ["L", "G", "E", "dock"]) o[k] = z[k] - W.T0;
      return o;
    };
    return { RN: W.plan.map(go), BASE: W.T0, END: W.ENDS.plan - W.T0, note: "" };
  };
  whole.why = () => (two ? whyBetween(two, W.planN) : "No flight found.");
  whole.time = (c) => {
    const R = route(at(c));
    return R ? cad(runsNew(R, many(R))) : null;
  };
  whole.game = gamePair;
}
function show() {
  if (!R) {
    heading();
    E("rorb").innerHTML = '<text x="280" y="250" text-anchor="middle">No flight found between these places</text>';
    for (const i of ["rtl", "rone", "rtab", "rfig", "rhow", "rsh"]) E(i).innerHTML = "";
    E("rsay").textContent = "";
    E("rbad").textContent = "";
    return;
  }
  heading();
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
// why the switch of an end cannot be changed on this route
function whyGrey(l, k) {
  const { X, Y, c } = l,
    s = k == "dep" ? X : Y;
  if (l.kind == "hop") return "This flight has no orbit.";
  if (l.past || l.tour) return "Always as recorded: this flight passes " + (l.past ? the(l.past) : "other bodies") + " on the way.";
  if (faces(l, s)) return `${The(s.b)} always shows the same side here, so there is nothing to wait for.`;
  if (l.kind == "same")
    return X.g || Y.g
      ? s.g || k == "arr" ? `The flight goes straight ${X.g ? "up" : "down"}.` : "The ship leaves when the landing place fits."
      : "On this short trip the ship can circle in one place only.";
  if (k == "dep" && c.m1) return `${The(c.m1)} has to be in place, so the ship circles until then.`;
  if (k == "arr" && c.m2) return `${The(c.m2)} has to be in place first, then the ship circles until the station comes round.`;
  return "Cannot be changed on this route.";
}
// How far each pass turned the path of the recorded flight: by: [body, degrees]. That of the moons it passes too (rest) is not worked out.
// left: the passes that check/tours.js left out, because they turned it by less than 5 degrees: [body, degrees, the moon passed with it].
function turnsBy(by, rest, left = []) {
  return (
    `In your flight ${list(by.map(([b, d], i) => `${b} ${i ? "" : "turned the path "}by ${some(Math.round(d), "degree")}`))}${rest.length ? ` (for ${list(rest.map(the))} it is not worked out)` : ""}.` +
    left.map(([b, d, m]) => ` ${The(b)} turned it by less than ${Math.ceil(d)} degree${Math.ceil(d) == 1 ? "" : "s"}, so the replays leave the pass by ${the(b)}${m ? ` and ${the(m)}` : ""} out.`).join("")
  );
}
function orbits() {
  const z = R.legs[R.legs.length - 1],
    old = mo == "old",
    trips = (RU.plan || []).flatMap((r) => r.o),
    need = new Set(trips.map((q) => q.need).filter(Boolean)),
    // the trip with the largest corner of a turned way in, or out
    most = (k) => trips.reduce((a, q) => (Math.abs(q[k] || 0) > Math.abs(a[k] || 0) ? q : a), {}),
    [bend, out, past] = [most("bend"), most("out"), most("turned")];
  E("rst")
    .querySelectorAll("[data-sw]")
    .forEach((q) => {
      const k = q.dataset.p,
        l = legAt(+q.dataset.i, k);
      if (!l) return; // the cards are drawn again after a change of the list
      const free = k == "via" || ends(l)[k][1],
        why = q.parentNode.querySelector("small");
      q.value = +(k == "via" ? !!l.via : on(l, k));
      q.disabled = old || !free;
      q.parentNode.hidden = k == "via" && !(l == z && canVia(l));
      why.textContent = free || old ? "" : whyGrey(l, k);
    });
  const say = [];
  if (loop() && typeof useReplay != "function") say.push("The rules for loops are not worked out on this page yet. The times shown are those of a supply route.");
  if (old) {
    if (K().length) say.push(real() ? onTest(real()) : "This is an estimate: the game's own launches are here for the numbered examples and the trips between two places.");
    say.push("The loiter orbit switches of the stops say what the recorded flight did. They change the ideal flights only.");
  }
  else {
    if (need.size)
      say.push(
        "In some windows a straight way costs too much fuel, so the ship still circles" +
          (need.has("both") || need.size > 1 ? "" : need.has("dep") ? " before it leaves" : " when it arrives") +
          ".",
      );
    if (R.legs.some((l) => l.tour)) {
      const Q = (RU.plan || []).map((q) => q.o.find((q) => q.speed != null)).filter(Boolean),
        l = R.legs.find((l) => l.tour),
        [r] = RU.plan || [];
      if (r && !l.tour.M) {
        const v = r.o[0].l,
          near = r.o.filter((q) => q.near),
          at = near.map((q) => `passed ${the(q.l.Y.b)} ${lowKm(q.near, q.l.Y.b)} above the ground${Math.abs(q.near.burn) >= 20 ? ` with a burn of ${ms(Math.abs(q.near.burn))} there` : ""}`);
        say.push(`Your recorded flight ${list([`left the low orbit of ${the(v.X.b)} with a burn of ${ms(toLeave(v, ...l.tour.rec))}`, ...at])}.`);
        const by = near.map((q, k) => [the(q.l.Y.b), Math.abs(l.tour.fly[k][2]) / RAD]);
        say.push(turnsBy(by, l.tour.by || [], l.tour.left));
      } else if (r) say.push(turnsBy([[the(l.c.k2), (2 * Math.asin(1 / l.tour.way.e)) / RAD]], l.tour.M.slice(1)));
      say.push(
        `What does not fit is hidden at the edges of the planets' space: here corners of up to ${((n) => `${nf(n)} degree${n == 1 ? "" : "s"}`)(Math.round(Math.max(...Q.map((q) => q.tilt))))}, and speeds that differ by up to ${nf(Math.max(...Q.map((q) => q.speed)))} m/s in all.`,
      );
    }
    if (Math.abs(bend.bend) >= 1) {
      const pl = the(bend.l.Y.b);
      say.push(
        `${bend.l.c.m2 ? `The path is aimed so that ${pl} is in place, so` : "Where aiming costs too much fuel,"} the recorded way in is turned to the landing place. The path then has a corner of up to ${turnedBy(bend.bend)} at the edge of ${pl}'s space. It is hidden there: the picture changes from ${the(bend.l.c.m2 ? bend.l.c.k2 : "Sun")} to ${pl} at that moment.` +
          (Math.abs(bend.bend) > 90 ? ` Above 90 degrees the ship would cross ${pl}'s space first, so its icon jumps to where the way in begins.` : ""),
      );
    }
    if (Math.abs(past.turned) >= 1) {
      const m = past.l.Y.b,
        pl = the(O[m].par);
      say.push(
        `The ship comes when ${the(m)} and ${z.Y.g ? "the landing place" : "the station"} are in place together, so the recorded way in is turned to them. The path then has a corner of up to ${turnedBy(past.turned)} at the edge of ${pl}'s space.` +
          (Math.abs(past.turned) > 90 ? ` Above 90 degrees the ship would cross ${pl}'s space first, so its icon jumps to where the way in begins.` : ""),
      );
    }
    if (Math.abs(out.out) >= 1) {
      const pl = the(out.l.c.k1);
      say.push(
        `${cap(nm(out.l.X))} turns too slowly to aim from it, so the recorded way out is turned with it. The path then has a corner of up to ${turnedBy(out.out)} at the edge of ${pl}'s space, never more than ${OUTMOST}. Where it would be more, the ship leaves some days earlier or later, for more fuel.`,
      );
    }
  }
  E("rswn").textContent = say.join(" ");
}
// where the test flight that the game replayed stops, when that is another place than on the page
function onTest(G) {
  const base = G.stops.filter((s) => s.g && s.at.g && s.no > 1 && Math.hypot(s.lat - s.at.lat, near(s.lon - s.at.lon, 360)) > 1);
  const { game: first } = (K()[0].ph.find((p) => p.game.kind == "c") || { game: { lap: Infinity } }),
    wait = first.was || 0;
  return `This is what the game itself does with a test flight of ${find(same2) ? "this example" : "this trip"}.${wait > 0.9 * first.lap && !on(R.legs[0], "dep") ? ` That flight circled ${the(first.b)} for ${some(Math.round(wait / first.lap), "lap")} before it left.` : ""}${base.length ? ` It came down at ${list(base.map((s) => `${lat(s.lat).replace("equator", "the equator")}, ${lon(s.lon)}, on ${the(s.b)}`))}.` : ""} The bodies are where they really are, on their real orbits.`;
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
    ? `${copy1()}${i + 1}: ${what(p)[0].toLowerCase() + what(p).slice(1)}${w ? ", " + w : ""}. ${dur(p.b - T)} left.`
    : `${copy1()}${i + 1} is at ${nm(r.o[0].l.X)}. It leaves in ${dur(r.L - T)}.`;
  draw();
}
// the farthest point of a path past other planets: it can go out beyond both of its ends
function farthest(p) {
  if (!p.top) {
    p.top = 0;
    for (let i = 0; i <= 200; i++) p.top = Math.max(p.top, Math.hypot(...ship(p, p.a + ((p.b - p.a) * i) / 200)));
  }
  return p.top;
}
// how far the picture reaches when it follows the ship
function reach(p1, r, u) {
  if (p1.game) return reachGame(p1, u);
  const l = p1.r.l,
    b = frameOf(p1);
  let m = O[b].R;
  if (p1.k == "past") return p1.r.near.far;
  if (p1.way) return 1.03 * p1.way.far;
  if (p1.k == "in" && p1.r.way) return 1.6 * O[l.tour.M[0]].a;
  if (p1.k == "in") return 4.1 * O[l.Y.b].a;
  if (p1.k == "trip" && p1.r.path) return Math.max(l.c.r1, l.c.r2, farthest(p1)) * 1.03;
  if (p1.k == "trip" && l.kind == "cross") return Math.max(m, l.c.r1, l.c.r2);
  for (const s of [l.X, l.Y]) if (s.b == b && !(l.kind == "cross" && s.b != frameOf(p1))) m = Math.max(m, s.o.r);
  for (const z of r.ph)
    if (z.r === p1.r && frameOf(z) == b && (z.k == "circ" || (z.k == "circ2" && !z.r.hold)))
      m = Math.max(m, otherEnd(z));
  return m;
}
function stopR() {
  go = false;
  E("rplay").textContent = "Play";
}
// where Play ends: after the last ship, or after the last one that the map can show
function over() {
  const Q = K(),
    seen = Q.filter((r) => r.drawn !== false).pop();
  return Math.min(END, seen && T <= seen.end ? seen.end : Q[Q.length - 1].end);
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
    still = !p || p.k == "load" || p.k == "wait",
    till = over();
  let x = pace(
    {
      a,
      b,
      at: p ? (u) => ship(p, u) : (u) => spot(X, u),
      m: p ? reach(p, r, T) : X.r,
      lap: circ ? (p.k == "circ" ? p.r.Tp : p.r.Tb) : still ? ((p && (p.r.l.X.o || p.game.at)) || X).T || 0 : 0,
      keep: circ ? 3 : 0.25,
      least: p && p.k == "trip" ? 3 : 0,
      z: still ? STOP : p && !ship(p, T) ? 2.2 : 0,
    },
    T,
    dt,
  );
  // a flight of today's game may end a second after its last part
  if (x >= b) x = (p && p == r.ph[r.ph.length - 1] ? Math.max(b, r.end) : b) + 0.01;
  T = x;
  lt = n;
  if (T >= till) {
    T = till;
    stopR();
  }
  tickR();
  if (go) requestAnimationFrame(stepR);
}
E("rplay").onclick = () => {
  if (go) return stopR();
  if (!K().length) return;
  if (T >= over() - 1) T = T0;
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
    x = e.clientX - b.left,
    y = e.clientY - b.top,
    w = [...ROWS].reverse().find((w) => y >= w.y - 4);
  if (!w || !w.Q.length) return;
  const t = w.t(x),
    lane = Math.floor((y - w.y) / w.h);
  if (w.m != mo) {
    mode(w.m);
    modes();
  }
  // the ship under the pointer, with a little room beside a short bar
  const j = w.Q.findIndex((r, i) => w.lane[i] == lane && x >= w.X(r.L) - 3 && x <= w.X(r.end) + 3);
  if (j >= 0) return pick1(j, Math.min(w.Q[j].end, Math.max(w.Q[j].L + 1, t)));
  stopR();
  sel = null;
  T = t;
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
function mode(v) {
  mo = v;
  END = ENDS[v];
  T0 = startOf(v);
  stopR();
  sel = null;
  T = K().length ? K()[0].L : T0;
  ri = -1;
  show();
  toLink();
}
const modes = () => seg("rmo", MO, mo, mode);
modes();
// ---- the list of stops
function edit() {
  E("rst").innerHTML =
    ST.map((s, i) => {
      const last = i == ST.length - 1 && !BK,
        d = (n) => `data-i="${i}" data-p="${n}"`,
        sw = (n, t) =>
          `<label>${t}<select data-sw ${d(n)}><option value="1">Loiter orbit</option><option value="0">No loiter orbit</option></select><small></small></label>`;
      return `<li><div class="sh"><i style="background:${sc(R && R.P[i] ? R.P[i].o.no - 1 : i)}">${R && R.P[i] ? R.P[i].o.no : i + 1}</i><b>${i ? (last ? "Ends here" : "Stop") : "Starts here"}</b><span class="mv">${i ? `<button type="button" ${d("up")} aria-label="Move place ${i + 1} up">Up</button>` : ""}${ST.length > 2 ? `<button type="button" ${d("del")} aria-label="Remove place ${i + 1}">Remove</button>` : ""}</span></div>
<div class="sf"><label>Body<select ${d("b")}>${GR.map((g) => g.map((n) => `<option value="${n}" ${n == s.b ? "selected" : ""}>${"\u00a0\u00a0".repeat(Math.max(0, up(n).length - 2))}${n}</option>`).join("")).join("")}${s.b == DOT ? `<option selected>${DOT}</option>` : ""}</select></label><label>Place<select ${d("g")}>${s.b == DOT ? "" : '<option value="0">Orbit</option>'}${hasGround(s.b) ? `<option value="1" ${s.g ? "selected" : ""}>${s.b == DOT ? "Docked" : "Ground"}</option>` : ""}</select></label></div>
<div class="sf">${i || BK ? sw("arr", "On arrival") + sw("via", `On the way, round ${the(up(s.b).slice(-2)[0])}`) : ""}${last ? "" : sw("dep", "Before leaving")}</div>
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
    solve();
    edit();
  };
const spot0 = (s) => {
  const k = s.b == "Kerbin";
  s.lat = k ? KSC.lat : 0;
  s.lon = k ? KSC.lon : 0;
};
// slingshots and mother ships belong to the examples: another list of stops is an ordinary route
const special = (s) => s.past || s.tour || s.own || s.b == DOT;
const plain = () => ST.forEach((z) => ((z.past = z.tour = z.own = null), z.b == DOT && Object.assign(z, OR("Kerbin", O.Kerbin.lo))));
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
    if (l.b == DOT) ST.push(OR("Kerbin", O.Kerbin.lo));
    else ST.push({ ...l, past: null, tour: null, own: null, g: l.g ? 0 : l.g, h: l.g ? O[l.b].lo : O[l.b].mid, stay: 10, dep: null, arr: null, via: null });
    return redo();
  }
  const i = +b.dataset.i;
  plain();
  if (b.dataset.p == "del") ST.splice(i, 1);
  else ST.splice(i - 1, 0, ...ST.splice(i, 1));
  redo();
};
const here = (e) => (e[2] ? e[2] == SYS : !larger()), // an example, or a group of them, that this planet system has
  first = () => EXR.findIndex((e) => e[1] && here(e));
function examples() {
  let n = 0;
  E("rex").innerHTML =
    EXR.map((e, i) => {
      if (e[1]) return ++n && here(e) ? `<button type="button" data-i="${i}">${n}. ${e[0]}</button>` : "";
      return here(e) ? `${i ? "</div></div>" : ""}<div><p class="l">${e[0]}</p><div class="exg">` : "";
    }).join("") + "</div></div>";
}
examples();
// ---- the name of what is shown, over the results
const NUM = EXR.map((e, i) => (e[1] ? i : -1)).filter((i) => i >= 0),
  same1 = (S, Q) => S.length == Q.length && S.every((s, i) => keyOf(s) == keyOf(Q[i]) && ["past", "tour", "own", "wl"].every((k) => (s[k] || 0) == (Q[i][k] || 0))),
  ENDINGS = ["dep", "arr", "via"],
  same2 = (S, Q) => same1(S, Q) && S.every((s, i) => ENDINGS.every((k) => (s[k] ?? null) == (Q[i][k] ?? null))),
  // the number of the example that the list of stops is, with the same loiter orbits when there is one, 0 for a route of one's own
  find = (f) => 1 + NUM.findIndex((i) => here(EXR[i]) && f(ST, EXR[i][1]())),
  number = () => find(same2) || find(same1);
// what the page says about this example alone
const noteOf = () => {
  const n = BK ? 0 : find(same2);
  return (n && EXR[NUM[n - 1]][3]) || "";
};
function heading() {
  const n = BK ? 0 : number(),
    changed = n && !same2(ST, EXR[NUM[n - 1]][1]());
  E("rname").textContent = n
    ? `${n}. ${EXR[NUM[n - 1]][0]}${changed ? ", with other loiter orbits" : ""}`
    : R
      ? `Your route: ${R.P.map((p, i) => (i ? bare(p) : cap(bare(p)))).join(", ")}`
      : "Your route";
  // a trip that was opened from the list of all trips goes on through that list
  const t = tripListed ? TT.findIndex((t) => same2(ST, t.S())) : -1,
    at = t < 0 ? n : t + 1,
    to = t < 0 ? (k) => load(NUM[k], true) : tripShow;
  E("rprev").disabled = at == 1;
  E("rnext").disabled = at == (t < 0 ? NUM : TT).length;
  E("rprev").onclick = () => to(Math.max(0, at - 2));
  E("rnext").onclick = () => to(at);
  E("rlist").textContent = t < 0 ? "All examples" : "All trips";
  E("rlist").onclick = () => (t < 0 ? open("e") : (open("t"), scrollTo(0, tripTop)));
  E("rex")
    .querySelectorAll("button")
    .forEach((b) => b.setAttribute("aria-pressed", !!n && NUM[n - 1] == b.dataset.i));
}
const go2 = (id) => E(id).scrollIntoView({ behavior: matchMedia("(prefers-reduced-motion:reduce)").matches ? "auto" : "smooth" });
function load(i, show) {
  tripListed = false;
  if (!here(EXR[i])) system(EXR[i][2] || STOCK);
  limits();
  ST = EXR[i][1]();
  BK = false;
  vw = "auto";
  solve();
  edit();
  if (show) toRoute();
}
// the first tab with the route that is set, from its name and map on
function toRoute() {
  if (tab != "r") open("r");
  go2("res");
}
E("rex").onclick = (e) => {
  const b = e.target.closest("button");
  if (!b) return;
  leave();
  load(+b.dataset.i, true);
};
let ow = innerWidth;
addEventListener("resize", () => {
  if (innerWidth != ow) {
    ow = innerWidth;
    if (tab == "r") show();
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
    const S = [...rows].sort((a, b) => a.c - b.c || a.tot - b.tot || a.x - b.x),
      fuel = loop() ? "" : "<th>Extra fuel</th>",
      equal = rows.length == 2 ** F.length && S.length > 1 && S[S.length - 1].c < 1.01 * S[0].c;
    E("rcmpt").innerHTML =
      `<thead><tr>${F.map(([i, k]) => `<th class="l">${cap(nm(R.P[i]))}, ${k == "dep" ? "before leaving" : k == "arr" ? "on arrival" : "on the way, round " + the(legAt(i, k).c.k2)}</th>`).join("")}<th>Between ${loop() ? "launches" : "deliveries"}</th><th>One flight</th>${fuel}<th></th></tr></thead><tbody>` +
      S.map(
        (r) =>
          `<tr${r.key == now ? ' class="on"' : ""}>${[...r.key].map((v) => `<td class="l">${+v ? "Loiter orbit" : "None"}</td>`).join("")}<td>${r.c < Infinity ? dur(r.c) : "only once"}</td><td>${dur(r.tot)}</td>${fuel && `<td>${r.x >= 0.05 ? ms(r.x) : "none"}</td>`}<td>${r.key == now ? "shown" : `<button type="button" data-key="${r.key}">Show</button>`}</td></tr>`,
      ).join("") +
      "</tbody>";
    E("rcmpn").textContent =
      (rows.length < 2 ** F.length ? "Working out the rest... " : "") +
      (equal ? `The loiter orbits make no difference in how often a ${copy1().toLowerCase().trim()} comes here, only in the time of one flight. ` : "") +
      "Shortest time first, ideal timing. Where a flight without a loiter orbit costs too much fuel, the ship circles after all." +
      (all.length > LOITER ? ` This route has ${all.length} switches; only the first ${LOITER} are compared.` : "");
  };
  let n = 0;
  const step = () => {
    if (me != cjob) return;
    for (const t = Date.now(); n < 2 ** F.length && Date.now() - t < 60; n++) {
      const key = F.map((_, j) => ((n >> j) & 1 ? 0 : 1)).join(""),
        S = ST.map((s) => ({ ...s }));
      F.forEach(([i, k], j) => (S[i][k] = key[j] == "1"));
      const r = route(S, BK),
        q = r ? runsNew(r, many(r)) : [];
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
function address(h) {
  try {
    history.replaceState(null, "", h);
  } catch (e) {} // a page inside another one may not change its address
}
// before a list is left for a route in it: "Back" in the browser goes to the list again, where it was scrolled to
function leave() {
  toLink();
  try {
    history.replaceState({ y: scrollY }, "", location.hash);
    history.pushState(null, "", location.hash);
  } catch (e) {}
}
function toLink() {
  if (tab == "t") return address("#trips" + tripAddress());
  if (tab == "p") return address("#pushed" + PUSHED.link() + (SYS == STOCK ? "" : "&" + SYS) + (REP == "loop" ? "&loop" : "") + (mo == "old" ? "&today" : ""));
  if (tab == "d") return address("#depot" + DEPOTS.link());
  if (tab == "e") return address("#examples" + (SYS == STOCK ? "" : "&" + SYS) + (REP == "loop" ? "&loop" : ""));
  const bit = (v) => (v == null ? "" : +v);
  const s = ST.map((s) =>
    [s.b, s.g ? "g" : "o", ...(s.g ? [num(s.lat), num(s.lon)] : [num(s.h), ""]), bit(s.dep), bit(s.arr), bit(s.via), s.wl || "", s.past || "", s.tour || "", s.own ? 1 : ""].join(",").replace(/,+$/, ""),
  ).join(";");
  const two = [A.g ? [A.b, "g", ...(A.low ? [1] : [])] : [A.b, "o", num(A.h), num(A.hi)], [Z.b, "o", num(Z.h), num(Z.hi), num(Z.tilt), num(Z.turn)]].map((z) => z.join(",")).join(";");
  address("#stops=" + encodeURIComponent(s).replace(/%2C/g, ",").replace(/%3B/g, ";") + (SYS == STOCK ? "" : "&" + SYS) + (REP == "loop" ? "&loop" : "") + (mo == "old" ? "&today" : "") + (tab == "s" ? "&two=" + two : ""));
}
function fromLink() {
  let h;
  try {
    h = decodeURIComponent(location.hash);
  } catch (e) {
    return false;
  }
  return goTo(h);
}
// h: an address. The number of an example alone, as in #59, or with &loop, &today, &two= and other planets, as in #5&x25; one of the lists, #examples or #trips; the
// pushed station, #pushed; the shared depot, #depot; or a whole setup
function goTo(h) {
  if (/^#(trips|examples|pushed|depot)(&|$)/.test(h)) return listFrom(h);
  let m = /^#(\d+)(&|$)/.exec(h);
  if (m && NUM[m[1] - 1]) {
    REP = /&loop(&|$)/.test(h) ? "loop" : "route";
    mo = /&today(&|$)/.test(h) ? "old" : "plan";
    tab = "r";
    engine();
    load(NUM[m[1] - 1]);
    const v = Object.keys(SYSTEMS).find((k) => new RegExp(`&${k}(&|$)`).test(h));
    if (v && !EXR[NUM[m[1] - 1]][2]) among(v);
    tab = pair(h) ? "s" : "r";
    modes();
    replays();
    tabs();
    view(tab);
    if (tab == "s") top_();
    else go2("res");
    return true;
  }
  if (!(m = /^#stops=([^&]+)/.exec(h))) return false;
  const was = SYS;
  system(Object.keys(SYSTEMS).find((k) => new RegExp(`&${k}(&|$)`).test(h)) || STOCK);
  if (setup(m[1], h)) return true;
  system(was);
  return false;
}
// #examples, #trips, #pushed or #depot, with &loop, &opm (or another planet system) and what the trips are narrowed to or what became of the station
function listFrom(h) {
  const y = (history.state || {}).y || 0;
  system(Object.keys(SYSTEMS).find((k) => new RegExp(`&${k}(&|$)`).test(h)) || STOCK);
  REP = /&loop(&|$)/.test(h) ? "loop" : "route";
  tab = "r"; // the first tab gets its route by the rules it flies there
  engine();
  load(first());
  replays();
  if (h.startsWith("#trips")) tripsFrom(h);
  if (h.startsWith("#pushed")) {
    mo = /&today(&|$)/.test(h) ? "old" : "plan";
    modes();
    PUSHED.read(h);
  }
  if (h.startsWith("#depot")) DEPOTS.read(h);
  open({ "#trips": "t", "#pushed": "p", "#depot": "d" }[h.split("&")[0]] || "e");
  scrollTo(0, y);
  return true;
}
// a setup from the address: the stops, then the marks for the planets, for a loop and for today's game, then the two stations
function setup(stops, h) {
  const lim = (v, a, b) => Math.min(b, Math.max(a, +v || 0)),
    bit = (v) => (v == "1" ? true : v == "0" ? false : null);
  const S = stops.split(";").slice(0, 8).map((t) => {
    const [b, g, p, q, dep, arr, via, wl, past, tour, own] = t.split(",");
    if (!NAMES.includes(b) && b != DOT) return null;
    const s = g == "g" && hasGround(b) ? GD(b, lim(p, -85, 85), lim(q, -180, 180)) : OR(b, b == DOT ? +p || 0 : lim(p, hmin(b), hmax(b)));
    if (b == DOT && g == "g") s.g = 1;
    Object.assign(s, { dep: bit(dep), arr: bit(arr), via: bit(via), wl: lim(wl, 0, 10) });
    if (NAMES.includes(past)) s.past = past;
    if (Object.hasOwn(TOURS, tour || "") && !larger()) s.tour = tour;
    if (own == "1") s.own = 1;
    return s;
  });
  if (S.length < 2 || S.includes(null)) return false;
  const old = ST;
  ST = S;
  BK = false;
  vw = "auto";
  REP = /&loop(&|$)/.test(h) ? "loop" : "route";
  mo = /&today(&|$)/.test(h) ? "old" : "plan";
  replays();
  tab = "r"; // the route comes first, also when the other part of the page is opened after it
  engine();
  if (!ST.some(special)) fixS();
  solve();
  if (!R) {
    ST = old;
    solve();
    return false;
  }
  modes();
  edit();
  tab = pair(h) ? "s" : "r";
  tabs();
  view(tab);
  toLink();
  return true;
}
// the two stations of the other tab, when the address has them
function pair(h) {
  const lim = (v, a, b) => Math.min(b, Math.max(a, +v || 0)),
    d = /&two=([^&]+)/.exec(h),
    [a, z] = d ? d[1].split(";").map((t) => t.split(",")) : [];
  if (!(d && z && NAMES.includes(a[0]) && NAMES.includes(z[0]) && (a[1] != "g" || (a[0] == z[0] && hasGround(a[0]))))) return false;
  const at = (s) => {
    const q = lim(s[2], hmin(s[0]), hmax(s[0]));
    return { b: s[0], h: q, hi: Math.max(q, lim(s[3], hmin(s[0]), hmax(s[0]))) };
  };
  A = a[1] == "g" ? { b: a[0], g: true, low: a[2] == "1", h: O[a[0]].lo, hi: O[a[0]].lo } : { ...at(a), g: false };
  Z = { ...at(z), tilt: lim(z[4], 0, 180), turn: lim(z[5], 0, 355) };
  apart();
  return true;
}
addEventListener("hashchange", fromLink);
const copy = async (e) => {
  toLink();
  let ok = true;
  try {
    await navigator.clipboard.writeText(location.href);
  } catch (e) {
    ok = false;
  }
  const say = e.target.nextElementSibling;
  say.textContent = ok ? "Copied. Opening the link shows this setup again." : "The address of this page is the link: copy it from the address bar.";
  clearTimeout(toLink.h);
  toLink.h = setTimeout(() => (say.textContent = ""), 6000);
};
document.querySelectorAll(".lk button").forEach((b) => (b.onclick = copy));
let tab = "r";
const PUSHED = pushed(),
  DEPOTS = shared();
// which rules the ships fly by: those of loops only for the route part of the page (route.js has them when it has useReplay)
const engine = () => typeof useReplay == "function" && useReplay(loop() ? "loop" : "route"),
  replays = () =>
    seg(
      "rep",
      [
        ["route", "Supply route"],
        ["loop", "Looped mission"],
      ],
      REP,
      (v) => {
        REP = v;
        modes();
        engine();
        ri = -1;
        solve();
        edit();
        if (tab == "t") tripsShow();
        if (tab == "p") PUSHED.show();
        toLink();
      },
    );
function view(v) {
  tab = v;
  engine();
  E("rep").parentNode.hidden = v == "s" || v == "d";
  E("sys").parentNode.hidden = v == "d"; // a depot is the same round every planet
  E("sysn").hidden = v == "d" || !E("sysn").textContent;
  for (const [i, k] of [["vR", "r"], ["vE", "e"], ["vT", "t"], ["vP", "p"], ["vD", "d"], ["vS", "s"]]) E(i).hidden = v != k;
  stopR();
  stop();
  PUSHED.halt();
  if (v == "r") show();
  else if (v == "t") tripsShow();
  else if (v == "p") PUSHED.show();
  else if (v == "d") DEPOTS.show();
  else if (v == "s") use(now2());
  if (toLink.on) toLink();
}
const tabs = () =>
  seg(
    "tabs",
    [
      ["r", "Whole routes"],
      ["e", "Examples"],
      ["t", "All trips"],
      ["p", "Pushed station"],
      ["d", "Shared depot"],
      ["s", "Two stations in detail"],
    ],
    tab,
    view,
  );
function open(v) {
  view(v);
  tabs();
  scrollTo(0, 0);
}
// ---- the planet system: everything on the page that names or lists bodies follows it
function system(name) {
  if (name == SYS) return;
  tripListed = false; // the list is one of the other planets
  useSystem(name);
  newBodies();
  systems();
  examples();
  limits();
}
// what grows with the planets
function limits() {
  E("sysn").hidden = !larger();
  E("sysn").textContent = "";
  if (!larger()) return;
  const kept = 700 * GROW,
    clean = 1000 * GROW,
    // from noon to noon, as a clock on the ground there counts
    day = 1 / (O.Kerbin.w / TAU - 1 / O.Kerbin.T);
  E("sysn").textContent =
    `A low orbit round Kerbin is ${nf(GROW, 2)} times as fast here as in stock, and the speed limits of the rules grow with it: aiming a path may cost ${nf(AIM())} m/s (stock 100), ` +
    `a burn between planets is kept from ${nf(kept)} m/s on (stock 700), and the speeds of a clean launch may differ by ${nf(clean)} m/s (stock 1,000). ` +
    "Today's game has the same. " +
    `All times on this page are in days of 6 hours and years of 426 days, as in stock. Kerbin's own day is ${+(day / 3600).toFixed(1)} hours here, and its year ${nf(O.Kerbin.T / day)} of those days` +
    (SYS == "jnsq" ? ": the clock of the game counts in them (Kronometer, which JNSQ sets up), so it shows half as many days." : ".");
}
const systems = () =>
  seg("sys", Object.entries(SYSTEMS), SYS, (v) => {
    among(v);
    toLink();
  });
// The route that is set, among the planets v. It stays where all of its places exist there too, and a flight past several planets is one of
// stock: else the first example comes in its place, and the page says so.
function among(v) {
  system(v);
  if (tab == "t") tripsShow();
  if (tab == "p") PUSHED.show();
  if (!ST.every((s) => O[s.b] && (!s.past || O[s.past]) && !(s.tour && larger()))) {
    const why = ST.some((s) => s.tour) ? "passes several planets and is worked out for the stock planets only" : "has a place that is not among these planets";
    load(first());
    E("sysn").textContent = `The flight you had ${why}, so this is the first example. ` + E("sysn").textContent;
    E("sysn").hidden = false;
  } else {
    for (const s of ST) if (s.b != DOT) s.h = Math.min(hmax(s.b), Math.max(hmin(s.b), s.h || O[s.b].lo));
    if (!ST.some(special)) fixS();
    solve();
    edit();
  }
}
systems();
replays();
tabs();
E("rask").hidden = !ASK.length;
if (ASK.length)
  E("rask").innerHTML = `<p class="l">Questions for you</p><ul>${ASK.map(([q, yes, see]) => `<li><b>${q}</b> Recommended: ${yes}. See ${see}.</li>`).join("")}</ul>`;
// a link to an example works again when the address still names it
for (const i of ["vR", "vE"]) E(i).addEventListener("click", (e) => {
  const a = e.target.closest('a[href^="#"]');
  if (!a || e.ctrlKey || e.metaKey || e.shiftKey) return;
  e.preventDefault();
  goTo(a.getAttribute("href"));
});
changed = () => {
  if (toLink.on && tab == "s") toLink();
};
if (!fromLink()) load(first());
setTimeout(() => (toLink.on = true), 400); // the plain address stays until something is changed
window.RT = {
  blind: false,
  get depot() {
    return { link: DEPOTS.link() };
  },
  get trips() {
    return allTrips();
  },
  ship,
  truly,
  the,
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
  get T() {
    return T;
  },
  get T0() {
    return T0;
  },
  load,
  set(v) {
    T = v;
    tickR();
  },
  mode,
  reach,
  O,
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
