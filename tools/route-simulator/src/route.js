// ---- whole routes: takeoff, stops, landing. One recorded flight, then the runs that repeat it.
const RAD = Math.PI / 180;
// stop: {b, g: on the ground, h km, lat, lon, stay s}
// wl, only at the start: the laps this recording waited in a low orbit before it flew up to a station round the same body.
const keyOf = (s) => (s.g ? `${s.b} g ${s.lat} ${s.lon}` : `${s.b} o ${s.h}`);
const waits = (S) => (S[0].g && S[1] && !S[1].g && S[1].b == S[0].b ? S[0].wl || 0 : 0);
// at: the places of the stations at time 0, when another recording has set them already
function build(stops, back, wl = waits(stops), at = null) {
  const S = back ? [...stops, { ...stops[0] }] : stops,
    ob = {},
    P = S.map((s, i) => {
      const q = O[s.b],
        h = s.g ? q.lo : s.h,
        k = keyOf(s);
      if (!ob[k]) {
        const r = q.R + h * 1e3;
        ob[k] = {
          key: k,
          b: s.b,
          g: s.g,
          h,
          r,
          T: s.g ? rot(s.b) : per(q.mu, r),
          lat: s.g ? s.lat : 0,
          no: i + 1,
          th: s.g ? s.lon * RAD : null,
          quarter: per(q.mu, q.R + q.lo * 1e3) / 4,
        };
      }
      return {
        ...s,
        o: ob[k],
        up: s.g ? ob[k].quarter : 0,
        sw: s.g ? Math.PI / 2 : 0,
        dn: s.g ? ob[k].quarter : 0,
        sd: s.g ? Math.PI / 2 : 0,
      };
    });
  const ang = (o, t) => (o.th == null ? (o.th = ((o.no * 137.5) % 360) * RAD) : o.th) + (TAU * t) / o.T,
    legs = [];
  if (at) for (const k in ob) ob[k].th = at[k];
  let t = 0;
  for (let i = 0; i < P.length - 1; i++) {
    const X = P[i],
      Y = P[i + 1],
      l = { i, X, Y, ang };
    if (X.b == Y.b) {
      if (X.g && Y.g) {
        const v = (s) => [
            Math.cos(s.lat * RAD) * Math.cos(s.lon * RAD),
            Math.cos(s.lat * RAD) * Math.sin(s.lon * RAD),
            Math.sin(s.lat * RAD),
          ],
          a = v(X),
          b = v(Y);
        l.arc = Math.acos(Math.max(-1, Math.min(1, a[0] * b[0] + a[1] * b[1] + a[2] * b[2])));
        l.kind = "hop";
        l.dur = 600 + (l.arc / TAU) * 4 * X.o.quarter;
        l.s0 = t;
        l.e0 = t + l.dur;
      } else {
        const c = same(X.b, [X.o.h, X.o.h], [Y.o.h, Y.o.h]);
        l.kind = "same";
        l.c = c;
        l.off = X.up + c.tau + Y.dn;
        l.w = i ? 0 : wl * X.o.quarter * 4;
        const C = X.sw + Math.PI + Y.sd,
          wx = TAU / X.o.T,
          wy = TAU / Y.o.T;
        l.s0 = t;
        if (Y.o.th == null) Y.o.th = ang(X.o, t) + C - wy * (t + l.off + l.w);
        else if (Math.abs(wx - wy) > 1e-9) {
          const f = ang(X.o, t) + C - ang(Y.o, t + l.off),
            d = wx - wy;
          l.s0 = t + mod(d > 0 ? -f : f, TAU) / Math.abs(d);
        }
        l.e0 = l.s0 + l.off + l.w;
        l.x = { ...c, TA: X.o.T, TB: Y.o.T, tau: l.off };
      }
    } else {
      const c = cross(X.b, X.o.h, Y.b, Y.o.h);
      l.kind = "cross";
      l.c = c;
      if (Y.past) l.past = Y.past;
      if (Y.tour) l.tour = TOURS[Y.tour];
      if (!c.turn) {
        let g = t + X.up;
        const e = g + c.tau;
        if (!c.k1) {
          const f = ang(X.o, t) + X.sw + Math.PI - c.a2 - c.w2 * e,
            q = (X.o.quarter * 2) / Math.PI;
          if (X.g && Math.abs(X.o.T / O[c.k2].T - 1) < 1e-5) {
            const w = mod(-f, TAU) / (1 - c.w2 * q);
            X.sw += w;
            X.up += w * q;
            g += w * q;
          } else g += mod(-f, TAU) / (TAU / X.o.T - c.w2);
        } else if (Y.o.th == null) Y.o.th = c.a1 + c.w1 * g + Math.PI + Y.sd - (TAU * (e + Y.dn)) / Y.o.T;
        else {
          const f = ang(Y.o, e + Y.dn) - Y.sd - c.a1 - c.w1 * g - Math.PI,
            q = (Y.o.quarter * 2) / Math.PI;
          if (Y.g && Math.abs(Y.o.T / O[c.k1].T - 1) < 1e-5) {
            const w = mod(f, TAU) / (1 - (TAU / Y.o.T) * q);
            Y.sd += w;
            Y.dn += w * q;
          } else g += mod(-f, TAU) / (TAU / Y.o.T - c.w1);
        }
        c.W0 = g;
      }
      const r = crossGen(c, t, 0, { up: X.up, dn: Y.dn, s0: 0, e0: 0 });
      if (!r) return null;
      l.s0 = r.L;
      l.e0 = r.dock;
      l.G0 = r.G;
      l.E0 = r.E;
      l.x = {
        TA: X.g && locked(X.b) ? 0 : X.o.T,
        TB: Y.g && locked(Y.b) ? 0 : Y.o.T,
        s0: l.s0,
        e0: l.e0,
        up: X.up,
        dn: Y.dn,
      };
      if (l.tour) {
        const z = l.tour.rec;
        l.s0 = l.x.s0 = z[0] - X.up - c.la[0];
        l.e0 = l.x.e0 = z[z.length - 1] + c.lb[0] + Y.dn;
      }
    }
    legs.push(l);
    t = l.e0 + (P[i + 1].stay || 0);
  }
  for (const k in ob) ang(ob[k], 0);
  const cr = legs.findIndex((l) => l.kind == "cross");
  const R = { P, legs, ob: Object.values(ob), ang, cr, end0: legs[legs.length - 1].e0 };
  // the first trip that has to wait for a launch window: a turned one, or one up to Minmus, has none
  R.wi = legs.findIndex((l) => l.kind == "cross" && !turns(l) && !tilts(l));
  // the same stations, met by a flight that goes up at once
  if (wl) R.best = build(stops, back, 0, Object.fromEntries(R.ob.map((o) => [o.key, o.th])));
  return R;
}
// Which legs are flown on a turned path: the whole leg is turned round the axis of its planet to where the moon, or the
// ground, is now. A trip between a planet and its own moon, when that moon's orbit is round and not tilted; and a trip
// round one body with an end on the ground. Two stations round one body circle instead (the 2% rule).
const EVEN = { Mun: 1, Ike: 1, Laythe: 1, Vall: 1, Tylo: 1 };
const turns = (l) =>
  l.kind == "same" ? !!(l.X.g || l.Y.g) : l.kind == "cross" && !l.c.turn && !!(EVEN[l.c.k1 || l.c.k2] || TILT[l.c.k1]);
// Moons on a tilted orbit. The ship moves into the moon's plane on the way, or out of it on the way back. The page draws
// every orbit round, also the stretched ones of Gilly, Bop and Pol.
const TILT = {
  Minmus: { inc: 6 * RAD, lan: 78 * RAD },
  Gilly: { inc: 12 * RAD, lan: 80 * RAD },
  Bop: { inc: 15 * RAD, lan: 10 * RAD },
  Pol: { inc: 4.25 * RAD, lan: 2 * RAD },
};
const tilt = (l) => (l.kind == "cross" && !l.c.turn && TILT[l.c.k1 || l.c.k2]) || null,
  tilts = (l) => !!tilt(l) && !l.c.k1;
// what the change of plane costs at its cheapest place on the way. th: how far the moon is then from the line where the two
// planes cross
function wayTilt(l, th) {
  const lo = Math.min(l.c.r1, l.c.r2),
    hi = Math.max(l.c.r1, l.c.r2),
    e = (hi - lo) / (hi + lo),
    h = Math.sqrt(l.c.mu / ((2 * lo * hi) / (lo + hi))),
    up = Math.abs(Math.sin(tilt(l).inc) * Math.sin(th));
  let b = Infinity;
  for (let d = 90; d < 180; d += 0.5) {
    const s = up / Math.sin((180 - d) * RAD);
    if (s <= 1) b = Math.min(b, 2 * h * (1 + e * Math.cos(d * RAD)) * Math.sin(Math.asin(s) / 2));
  }
  return b;
}
// ---- the loiter orbits at the two ends of every trip, which the page can switch on and off at each stop
// dep: the ship circles the body it starts from before it flies on. arr: it circles its target before it docks or lands.
// For each end: what the rules say, and whether the other way can be flown at all. A trip from or to a moon of another
// planet has to wait for that moon already, so its orbit stays: a path can be aimed for one moving target at each end. Only a
// landing there can do without: its recorded way in is turned to its place (bend, in fly).
function ends(l) {
  const { X, Y, c } = l,
    fix = (s) => s.g && locked(s.b);
  if (l.kind == "hop") return { dep: [false, false], arr: [false, false] };
  // the slingshots are drawn with both orbits only
  if (l.past || l.tour) return { dep: [true, false], arr: [true, false] };
  if (l.kind == "same") {
    // a station at the very height of the low orbit: circling there never brings it nearer
    if (X.g) return { dep: [false, Math.abs(X.o.r / Y.o.r - 1) > 1e-3], arr: [false, false] };
    if (Y.g) return { dep: [false, false], arr: [false, true] };
    const p = c.pl.length > 1;
    return { dep: [true, true], arr: [p, p] };
  }
  if (!c.turn && (turns(l) || tilts(l))) return { dep: [tilts(l), true], arr: [!fix(Y), true] };
  if (!c.turn) return { dep: [!fix(X), false], arr: [!fix(Y), false] };
  return { dep: [!fix(X), !fix(X) && !c.m1], arr: [!fix(Y), !fix(Y) && (!c.m2 || Y.g)] };
}
const on = (l, k) => {
  const [v, free] = ends(l)[k];
  return free && l[k] != null ? l[k] : v;
};
// sets the switches of a route from its list of stops: dep and arr, where null or nothing is what the rules say, and via, an
// orbit round the planet on the last trip, to one of its moons. A route back home ends at its first stop.
function setEnds(R, S) {
  for (const q of [R, R.best])
    if (q)
      q.legs.forEach((l, i) => {
        const to = S[(i + 1) % S.length];
        l.dep = S[i].dep;
        l.arr = to.arr;
        l.via = i == q.legs.length - 1 && !!to.via && canVia(l);
      });
}
const canVia = (l) => l.kind == "cross" && !l.past && !l.tour && l.c.anc == "Sun" && !!l.c.m2;
// a ship in the low orbit of X from `a` on, first at the angle f0
function park(b, r, a, f0) {
  const T = per(O[b].mu, r);
  return { T, w: TAU / T, at: (t) => f0 + (TAU * (t - a)) / T };
}
// The most that aiming a path between two planets, or two moons, may cost more than the path with the orbits (m/s). Above it
// the orbit is flown after all.
const AIM = 100;
// A trip between a planet and its own moon. Without a departure orbit it is a turned leg: it leaves when its start stands to
// the moon as in the flight. With one it leaves at once and circles until it does. The way up to a tilted moon moves into the
// moon's plane on the way, so the moon can be met anywhere on its orbit, and the way back does the same.
function ownMoon(l, due, D, A) {
  const { X, Y, c } = l,
    m = c.k1 || c.k2,
    Tm = O[m].T,
    moon = (t) => O[m].l0 + (TAU * t) / Tm,
    f0 = l.ang(X.o, due) + X.sw,
    a = due + X.up,
    q = 1 / X.o.T - 1 / Tm,
    S = Math.abs(q) * Tm < 1e-5 ? 0 : 1 / Math.abs(q),
    p = D ? park(X.b, X.o.r, a, f0) : null,
    fix = Y.g && locked(Y.b);
  const L = D ? due : S ? l.s0 + Math.ceil((due - l.s0) / S - 1e-9) * S : due,
    lap = D ? TAU / (p.w - TAU / Tm) : 0,
    G = D ? a + (mod(l.ang(X.o, l.s0) + X.sw - moon(l.G0) - f0 + moon(a), TAU) / TAU) * lap : L + X.up,
    out = (r) => ({
      L: due,
      n: 0,
      Tp: D ? p.T : 0,
      nb: 0,
      ok: true,
      ...(D ? { at: p.at } : {}),
      ...r,
      x: (r.x || 0) + (tilt(l) ? wayTilt(l, moon(c.k2 ? r.E : r.G) - tilt(l).lan) : 0),
    });
  if (A || fix) {
    const E = G + c.tau,
      T = per(O[Y.b].mu, Y.o.r),
      b = !fix
        ? fit(Y.o.T, c.lb[0], c.lb[1], l.e0 + (Y.o.T * (G - l.G0)) / Tm - Y.dn - E)
        : A
          ? { w: T, n: 1, Tp: T }
          : { w: 0, n: 0, Tp: 0 };
    return out({ L, G, E, dock: E + b.w + Y.dn, nb: b.n, Tb: b.Tp });
  }
  // straight to the target: a path a little faster or slower than the flown one, so that the target is there on arrival
  if (c.k2) {
    const S2 = Y.o.T / (1 - Y.o.T / Tm),
      g1 = D ? p.at : (t) => l.ang(X.o, t - X.up) + X.sw,
      w = D ? p.w : TAU / X.o.T;
    for (let k = Math.ceil((a + 0.7 * c.tau - l.E0) / S2), z = 0; z < 2000; z++, k++) {
      const E = l.E0 + k * S2,
        g = E - c.tau + near(moon(E) - Math.PI - g1(E - c.tau), TAU) / w;
      if (Math.abs(g - E + c.tau) > 0.3 * c.tau) continue;
      const [G, x] = best((t) => costOf(c, moon(E) - g1(t), E - t), g, Math.min(0.1 * c.tau, 0.6 / w));
      if (G >= a - 1 && x <= c.max) return out({ L: D ? due : G - X.up, G, E, dock: E + Y.dn, x, aim: true });
    }
  } else {
    const g2 = (t) => l.ang(Y.o, t + Y.dn) - Y.sd,
      w = TAU / Y.o.T;
    for (let z = 0; z < 2000; z++) {
      const g = G + z * (D ? lap : S || 600),
        e = g + c.tau + near(moon(g) + Math.PI - g2(g + c.tau), TAU) / w;
      if (Math.abs(e - g - c.tau) > 0.3 * c.tau) continue;
      const [E, x] = best((t) => costOf(c, g2(t) - moon(g), t - g), e, Math.min(0.1 * c.tau, 0.6 / w));
      if (x <= c.max) return out({ L: D ? due : g - X.up, G: g, E, dock: E + Y.dn, x, aim: true });
    }
  }
  return null;
}
// A trip round one body with an orbit that is not in the rules: up from the ground at once, then low circles until the
// station is in place; or down at once, then low circles until the landing place is under the ship.
function round(l, due) {
  const { X, Y, c } = l,
    f0 = l.ang(X.o, due) + X.sw,
    a = due + X.up;
  if (X.g) {
    const p = park(X.b, X.o.r, a, f0),
      d = p.w - TAU / Y.o.T,
      w = mod((l.ang(Y.o, a + c.tau) - Math.PI - f0) * Math.sign(d), TAU) / Math.abs(d);
    if (!(w < 100 * KD)) return null;
    return { L: due, G: a + w, dock: a + w + c.tau, n: 0, Tp: p.T, nb: 0, x: 0, at: p.at, ok: true };
  }
  const E = a + c.tau,
    p = park(Y.b, Y.o.r, E, f0 + Math.PI),
    e = E + mod(l.ang(Y.o, E + Y.dn) - Y.sd - f0 - Math.PI, TAU) / (p.w - TAU / Y.o.T);
  return { L: due, G: a, E, dock: e + Y.dn, n: 0, Tp: 0, nb: 1, Tb: p.T, x: 0, at2: p.at, ok: true };
}
// A trip between two planets, or two moons, without an orbit at one end or both: the new path of each window leaves, or
// arrives, when the place at that end is where it has to be. null when that costs more than `lim` m/s.
function aimed(l, due, D, A, lim) {
  const { c, x, X, Y } = l,
    d1 = !D && x.TA,
    d2 = !A && x.TB,
    // the ship leaves and arrives on another side of the planet in every window: that side turns with the planet round `anc`, so
    // a place on the ground, or a station, is right when it stands to that side as in the recorded flight
    day = (T, b) => 1 / (1 / T - 1 / O[b].T),
    S1 = d1 && day(x.TA, X.b),
    S2 = d2 && day(x.TB, Y.b),
    list = (t, T, n) => Array.from({ length: 2 * n + 1 }, (_, i) => t + (i - n) * T);
  for (let j = Math.max(0, Math.floor((due - c.W0) / c.P)), z = 0; z < 400; z++, j++) {
    const W = c.W0 + j * c.P,
      F = W + c.tau,
      Gs = d1
        ? list(W + near(l.G0 + (S1 * (x.s0 + x.up - l.G0)) / x.TA - W, S1), Math.abs(S1), 1)
        : c.M1
          ? list(W + near(c.p1 - W, c.M1), c.M1, 3)
          : null,
      Es = (
        d2 ? list(F + near(l.E0 + (S2 * (x.e0 - x.dn - l.E0)) / x.TB - F, S2), Math.abs(S2), 2) : c.M2 ? list(F + near(c.p2 - F, c.M2), c.M2, 12) : []
      ).filter((e) => Math.abs(e - F) < 0.35 * c.tau);
    let b = null;
    const add = (g, e, q) => {
      if (!b || q < b.q) b = { g, e, q };
    };
    if (Gs && (d2 || c.M2)) for (const g of Gs) for (const e of Es) add(g, e, trip(c, g, e));
    else if (Gs)
      for (const g of Gs) {
        const [e, q] = best((e) => (e > g + 0.3 * c.tau ? trip(c, g, e) : 1e9), g + c.tau, 0.2 * c.tau);
        add(g, e, q);
      }
    else
      for (const e of Es) {
        const [g, q] = best((g) => (e > g + 0.3 * c.tau ? trip(c, g, e) : 1e9), e - c.tau, 0.2 * c.tau);
        add(g, e, q);
      }
    if (!b || !(b.q <= lim)) return null;
    const N = { w: 0, n: 0, Tp: 0 },
      a = D && x.TA ? fit(x.TA, c.la[0], c.la[1], b.g - x.up - x.s0) : N,
      L = b.g - x.up - a.w;
    if (L < due - 1) continue;
    const e = A && x.TB ? fit(x.TB, c.lb[0], c.lb[1], x.e0 - x.dn - b.e) : N;
    return { L, G: b.g, E: b.e, dock: b.e + e.w + x.dn, n: a.n, Tp: a.Tp, nb: e.n, Tb: e.Tp, x: b.q, aim: true, ok: true };
  }
  return null;
}
// To a moon of another planet by a low orbit round that planet: two trips in one. The first one no longer has to meet the
// moon, and the ship circles the planet until the moon is in the right place. The recorded flight had that orbit, so it costs
// nothing extra.
function byPlanet(l, due) {
  if (!l.v) {
    const { X, Y, c, i, ang } = l,
      p = O[c.k2],
      r = p.R + p.lo * 1e3,
      V = { b: c.k2, h: p.lo, stay: 0, up: 0, dn: 0, sw: 0, sd: 0, o: { b: c.k2, h: p.lo, r, T: per(p.mu, r), th: 0, no: 0 } };
    l.v = [
      { i, ang, X, Y: V, kind: "cross", c: cross(X.b, X.o.h, V.b, V.h), x: { ...l.x, TB: 0, e0: 0, dn: 0 }, s0: l.s0, G0: l.G0 },
      { i, ang, X: V, Y, kind: "cross", c: cross(V.b, V.h, Y.b, Y.o.h) },
    ];
  }
  const [u, v] = l.v,
    D = on(l, "dep"),
    A = on(l, "arr"),
    r = (!D && aimed(u, due, D, true, AIM)) || crossGen(u.c, due, 0, u.x);
  if (!r) return null;
  const c = v.c,
    Y = v.Y,
    m = O[c.k2],
    a = r.dock,
    p = park(v.X.b, v.X.o.r, a, 0),
    G = a + mod(m.l0 + (TAU * (a + c.tau)) / m.T - Math.PI, TAU) / (p.w - TAU / m.T),
    E = G + c.tau,
    b = A && !(Y.g && locked(Y.b)) ? fit(Y.o.T, c.lb[0], c.lb[1], l.e0 - Y.dn - E) : { w: 0, n: 0, Tp: 0 };
  const o = { L: a, G, E, dock: E + b.w + Y.dn, n: 0, Tp: p.T, nb: b.n, Tb: b.Tp, x: 0, at: p.at, ok: true, l: v, due: a };
  if (Y.g && !A && !locked(Y.b)) o.bend = corner(l, o);
  return [{ ...r, l: u, due }, { ...level({ ...v, e0: l.e0, E0: l.E0 }, o), l: v }];
}
// To a station round a planet by a slingshot past one of its moons (l.past): the moon has to be in place on arrival, so this
// is a trip to that moon and one from it, without a stop. The ship comes in along a hyperbola that touches the moon's orbit
// where the moon is. How the moon bends the path is not worked out: the ship leaves it on the way down to the station.
function bySling(l, due) {
  const m = O[l.past],
    p = O[m.par];
  if (!l.v) {
    const { X, Y, i, ang } = l,
      V = { b: m.n, h: m.lo, stay: 0, up: 0, dn: 0, sw: 0, sd: 0, o: { b: m.n, h: m.lo, r: m.R + m.lo * 1e3, T: 1, th: 0, no: 0 } },
      c = cross(X.b, X.o.h, V.b, V.h),
      at = (c.r1 + c.r2) / 2,
      vi = Math.abs(Math.sqrt(c.mu * (2 / c.r2 - 1 / at)) - Math.sqrt(c.mu / c.r2)),
      e = 1 + (m.a * vi * vi) / p.mu,
      nu = Math.acos(-1 / e);
    // the planet catches up with the ship, so the ship comes in from the planet's front: this fixes where the moon has to be
    c.p2 = mod((Math.PI / 2 + nu - m.l0 + p.l0) / (TAU / m.T - TAU / p.T), c.M2);
    // the way in from four times the moon's distance
    const a = m.a / (e - 1),
      F = Math.acosh((4 * m.a + a) / (a * e));
    l.in = { e, a, F, t: (e * Math.sinh(F) - F) * Math.sqrt(a ** 3 / p.mu) };
    l.v = [
      { i, ang, X, Y: V, kind: "cross", c, x: { ...l.x, TB: 0, e0: 0, dn: 0 }, s0: l.s0, in: l.in },
      { i, ang, X: V, Y, kind: "cross", c: cross(V.b, V.h, Y.b, Y.o.h), from: m.n },
    ];
  }
  const [u, v] = l.v,
    r = crossGen(u.c, due, 0, u.x);
  if (!r) return null;
  const G = r.dock,
    E = G + v.c.tau,
    w = ((m.l0 + (TAU * G) / m.T + Math.PI - l.ang(v.Y.o, E)) / TAU) * v.Y.o.T,
    b = fit(v.Y.o.T, v.c.lb[0], v.c.lb[1], w);
  return [
    { ...r, l: u, due },
    { L: G, G, E, dock: E + b.w, n: 0, Tp: 0, nb: b.n, Tb: b.Tp, x: 0, ok: true, l: v, due: G },
  ];
}
// A tour: slingshots past planets, or a pass by three moons of Jool. Its launches are searched by check/tours.js (a clean one, or the
// best one of 20 years) and kept in tours.json. Here they become trips from body to body, without a stop. The part near a
// planet keeps the recorded shape (near); it is turned so that what does not fit is shared by the way in and the way out.
function byTour(l, due) {
  const { X, Y, i, ang, tour: W } = l,
    q = W.q,
    n = q.length - 1;
  if (!l.v) {
    const V = q.slice(1, -1).map((b) => ({ b, h: O[b].lo, stay: 0, up: 0, dn: 0, sw: 0, sd: 0, o: { b, h: O[b].lo, r: O[b].R + O[b].lo * 1e3, T: 1, th: 0, no: 0 } })),
      S = [X, ...V, Y];
    l.v = q.slice(1).map((b, k) => ({ i, ang, X: S[k], Y: S[k + 1], kind: "cross", c: cross(S[k].b, S[k].h, S[k + 1].b, S[k + 1].h), from: k ? q[k] : null, tour: W }));
  }
  for (const w of W.L) {
    const t = w.t,
      a = fit(l.x.TA, l.c.la[0], l.c.la[1], t[0] - X.up - l.x.s0),
      L = t[0] - X.up - a.w;
    if (L < due - 1) continue;
    const m = l.v.map((v, k) => arcOf(v.c, t[k], t[k + 1])),
      o = l.v.map((v, k) => ({ L: k ? t[k] : L, G: t[k], E: t[k + 1], dock: t[k + 1], n: k ? 0 : a.n, Tp: k ? 0 : a.Tp, nb: 0, x: 0, ok: true, l: v, due, path: m[k].at }));
    W.fly.forEach((f, k) => {
      o[k].near = passBy(q[k + 1], f, m[k].in, m[k + 1].out);
      o[k + 1].after = o[k].near;
    });
    const z = o[n - 1];
    if (W.way) {
      const p = O.Jool;
      z.way = { ...W.way, w: w.w, mu: p.mu, at: z.E, T: hyp(W.way, p.mu, 1.6 * O[W.M[0]].a) };
      z.E = t[2];
    }
    const b = fit(Y.o.T, l.c.lb[0], l.c.lb[1], l.x.e0 - Y.dn - z.E);
    Object.assign(z, { dock: z.E + b.w + Y.dn, nb: b.n, Tb: b.Tp });
    z.tilt = w.c;
    z.speed = w.p;
    o[n - 1] = { ...level({ ...l.v[n - 1], e0: l.x.e0, E0: W.rec[W.rec.length - 1] }, z), l: l.v[n - 1] };
    return o;
  }
  return null;
}
// the path between two bodies from G to E: where the ship is at a moment, and which way it leaves and arrives, seen from the bodies
function arcOf(c, G, E) {
  const A = c.a1 + c.w1 * G,
    B = c.a2 + c.w2 * E - A,
    [p, q] = lamb(c.mu, c.r1, c.r2, B, E - G),
    v1 = Math.sqrt(c.mu / c.r1),
    v2 = Math.sqrt(c.mu / c.r2),
    s = 1 / (2 / c.r1 - (p[0] ** 2 + p[1] ** 2) / c.mu),
    k = Math.sqrt(Math.abs(s) ** 3 / c.mu),
    x = 1 - c.r1 / s,
    y = (c.r1 * p[0]) / Math.sqrt(c.mu * Math.abs(s)),
    C = s > 0 ? Math.cos : Math.cosh,
    S = s > 0 ? Math.sin : Math.sinh,
    j = Math.sign(s);
  const at = (u) => {
    const M = Math.min(E, Math.max(G, u)) - G;
    let h = s > 0 ? M / k : Math.asinh(M / k);
    for (let z = 0; z < 40; z++) h -= (j * (h - x * S(h)) + y * (j * (1 - C(h))) - M / k) / (j * (1 - x * C(h)) + y * S(h));
    const f = 1 - (s / c.r1) * (1 - C(h)),
      g = M - k * j * (h - S(h)),
      X = f * c.r1 + g * p[0],
      Y = g * p[1];
    return [X * Math.cos(A) - Y * Math.sin(A), X * Math.sin(A) + Y * Math.cos(A)];
  };
  return {
    at,
    out: [Math.hypot(p[0], p[1] - v1), Math.atan2(p[1] - v1, p[0]) + A],
    in: [Math.hypot(q[0] + v2 * Math.sin(B), q[1] - v2 * Math.cos(B)), Math.atan2(q[1] - v2 * Math.cos(B), q[0] + v2 * Math.sin(B)) + A],
  };
}
// the pass by a planet. f: the recorded speeds in and out, and by how much the planet turned the ship
function passBy(b, f, i, o) {
  const a = O[b].mu / ((f[0] + f[1]) / 2) ** 2,
    e = 1 / Math.sin(Math.abs(f[2]) / 2),
    s = Math.sign(f[2]),
    far = Math.max(8 * a * (e - 1), ...NAMES.filter((n) => O[n].par == b && O[n].a < O[b].soi / 2 && b == "Duna").map((n) => 2.4 * O[n].a)),
    w = { e, a, s, mu: O[b].mu, far };
  return { ...w, w: i[1] + near(o[1] - i[1], TAU) / 2 - (s * Math.PI) / 2, T: hyp(w, w.mu, far) };
}
// seconds from the lowest point of a hyperbola to the distance r, and the place on it t seconds after that point
function hyp({ e, a }, mu, r) {
  const F = Math.acosh((r / a + 1) / e);
  return (e * Math.sinh(F) - F) * Math.sqrt(a ** 3 / mu);
}
function onPass({ e, a, s, w, mu }, t) {
  const n = Math.sqrt(mu / a ** 3) * t;
  let F = Math.asinh(n / e);
  for (let i = 0; i < 30; i++) F -= (e * Math.sinh(F) - F - n) / (e * Math.cosh(F) - 1);
  const r = a * (e * Math.cosh(F) - 1),
    q = w + s * 2 * Math.atan(Math.sqrt((e + 1) / (e - 1)) * Math.tanh(F / 2));
  return [r * Math.cos(q), r * Math.sin(q)];
}
// where the ship is on that way in, s seconds before it passes the moon, seen from the planet; g: the moon's place then
function comesIn({ e, a, t }, s, g, M) {
  const n = Math.sqrt(M / a ** 3) * s;
  let F = Math.asinh(n / e + 1e-9);
  for (let i = 0; i < 30; i++) F -= (e * Math.sinh(F) - F - n) / (e * Math.cosh(F) - 1);
  const r = a * (e * Math.cosh(F) - 1),
    w = g - 2 * Math.atan(Math.sqrt((e + 1) / (e - 1)) * Math.tanh(F / 2));
  return [r * Math.cos(w), r * Math.sin(w)];
}
// A landing from a low orbit after a trip from another body: the page draws that orbit level, so it passes over the landing place
// on every lap and the ship lands within one. Where it arrives over the ground follows the side it comes from: the angle of
// the moon or planet the way in is timed by, as in the recorded flight. Bodies that always show one side need no wait.
function level(l, r) {
  const Y = l.Y;
  if (l.kind != "cross" || !Y.g || locked(Y.b) || r.bend || !(r.dock - Y.dn - r.E > 1)) return r;
  const m = O[l.c.anc == Y.b ? l.c.k1 : Y.b],
    p0 = park(Y.b, Y.o.r, 0, 0),
    f = l.ang(Y.o, l.e0) - Y.sd - p0.w * (l.e0 - Y.dn - l.E0) + (TAU * (r.E - l.E0)) / m.T,
    p = park(Y.b, Y.o.r, r.E, f),
    w = mod(l.ang(Y.o, r.E + Y.dn) - Y.sd - f, TAU) / (p.w - TAU / Y.o.T);
  return { ...r, dock: r.E + w + Y.dn, nb: 1, Tb: p.T, at2: p.at };
}
// Two planets whose launch window comes less than once in 20 years, or in 30 for Eeloo (only Jool and Eeloo: 34 years): a ship
// that would wait longer takes the cheapest path of those years.
function rare(l, due) {
  const { c, x } = l,
    max = (c.k1 == "Eeloo" || c.k2 == "Eeloo" ? 30 : 20) * KY;
  if (c.m1 || c.m2 || !(c.P > max)) return null;
  const w = crossGen(c, due, 0, x);
  if (w && w.G - due <= max) return null;
  let b = null;
  // every half year or so counted from the window, so that ships that wait together leave together
  const step = c.P / 80;
  for (let g = c.W0 + Math.ceil((due + 10 * KD - c.W0) / step) * step; g <= due + max; g += step)
    for (let f = 0.35; f <= 2; f += 0.03) {
      const q = trip(c, g, g + f * c.tau);
      if (!b || q < b.q) b = { q, g, e: g + f * c.tau };
    }
  const N = { w: 0, n: 0, Tp: 0 },
    a = x.TA ? fit(x.TA, c.la[0], c.la[1], b.g - x.up - x.s0) : N,
    e = x.TB ? fit(x.TB, c.lb[0], c.lb[1], x.e0 - x.dn - b.e) : N;
  return { L: b.g - x.up - a.w, G: b.g, E: b.e, dock: b.e + e.w + x.dn, n: a.n, Tp: a.Tp, nb: e.n, Tb: e.Tp, x: b.q, ok: true, rare: true };
}
// one leg flown from `due` on
function fly(l, due) {
  let r;
  const D = on(l, "dep"),
    A = on(l, "arr");
  if (l.kind == "hop") r = { L: due, G: due, E: due + l.dur, dock: due + l.dur, n: 0, nb: 0, x: 0 };
  else if (l.kind == "same") {
    const q = Math.abs(1 / l.X.o.T - 1 / l.Y.o.T),
      S = q * l.X.o.T < 1e-7 ? 0 : 1 / q,
      L = l.s0 + Math.ceil((due - l.s0) / (S || 1) - 1e-9) * S,
      pass = () => ({ L: (S ? L : due) - l.s0, dock: (S ? L : due) - l.s0 + l.off, n: 0, Tp: 0, x: 0, ok: true });
    if (turns(l)) {
      r = (D || A) && round(l, due);
      if (r) return { E: r.dock - l.Y.dn, ...r, l, due };
      r = pass();
    } else if (D && (A || l.c.pl.length < 2)) r = sameGen(l.x, due - l.s0, l.e0 - l.s0);
    else if (!D && !A) r = pass();
    else {
      // circles only beside the first station, or only beside the second one
      const pl = l.x.pl.map((p, i) => ((i ? A : D) ? p : { ...p, la: [1, 0] }));
      r = sameGen({ ...l.x, pl, lim: pl[D ? 0 : 1].la }, due - l.s0, l.e0 - l.s0);
    }
    if (!r) return null;
    r = { nb: 0, ...r, L: r.L + l.s0, dock: r.dock + l.s0 };
    r.G = r.L + l.X.up + r.n * r.Tp;
    r.E = r.nb ? r.G + l.c.tau : r.dock - l.Y.dn;
  } else if (!l.c.turn && (turns(l) || tilts(l))) {
    r = ownMoon(l, due, D, A);
    if (!r) r = { ...ownMoon(l, due, D, true), need: "arr" };
  } else if (l.via) return byPlanet(l, due);
  else if (l.past) return bySling(l, due);
  else if (l.tour) return byTour(l, due);
  else {
    // An end that cannot be aimed for a fair price: a landing turns the recorded way in to its place, which leaves a corner
    // at the edge of the target's space (bend, degrees; above 90 the icon jumps there). Any other end gets its orbit after all.
    const e = ends(l),
      d = D || !e.dep[1],
      a = A || !e.arr[1],
      q0 = rare(l, due),
      r0 = q0 || crossGen(l.c, due, 0, l.x),
      go = (d, a) => (!a && l.c.m2 ? null : aimed(l, due, d, a, (r0 ? r0.x : 0) + AIM));
    if (!q0 && (!d || !a)) r = go(d, a) || (!d && !a && ((!l.Y.g && tag(go(false, true), "arr")) || tag(go(true, false), "dep")));
    if (!r && !q0 && !a && l.Y.g) {
      const u = { ...l, x: { ...l.x, TB: 0 } };
      r = (!d && aimed(u, due, d, true, (r0 ? r0.x : 0) + AIM)) || tag(crossGen(l.c, due, 0, u.x), d ? null : "dep");
      if (r) r = { ...r, bend: corner(l, r) };
    }
    if (!r) r = tag(r0, !d || !a ? (d ? "arr" : a ? "dep" : "both") : null);
  }
  // the mission's own mother ship is wherever the ship arrives: nothing to circle for
  if (r && l.Y.own && l.kind == "cross") r = { ...r, dock: r.E, nb: 0 };
  return r && { ...level(l, r), l, due };
}
// how far the recorded way in is turned for a landing (degrees), measured from the side the ship comes from, which turns with
// the planet
const corner = (l, r) => 360 * near((r.dock - l.e0) / l.Y.o.T - (r.E - l.E0) / O[l.Y.b].T, 1);
const tag = (r, need) => r && (need ? { ...r, need } : r);
function runNew(R, due, minG = -1) {
  const go = (d) => {
    let t = d,
      o = [];
    for (const l of R.legs) {
      const r = fly(l, l.i == R.wi ? Math.max(t, minG) : t);
      if (!r) return null;
      o = o.concat(r);
      t = o[o.length - 1].dock + (l.Y.stay || 0);
    }
    return o;
  };
  let o = go(due);
  if (!o) return null;
  if (R.wi > 0) {
    // the legs before this one are one flight each, so its place in the list is its number
    const w = o[R.wi].L - (o[R.wi - 1].dock + R.legs[R.wi].X.stay);
    if (w > 3600)
      for (const f of [0.995, 0.98, 0.95, 0.9, 0.8, 0.6, 0.3]) {
        const q = go(due + f * w);
        if (q && q[R.wi].G <= o[R.wi].G + 1) {
          o = q;
          break;
        }
      }
  }
  return pack(R, o);
}
function pack(R, o) {
  return { o, L: o[0].L, end: o[o.length - 1].dock, ph: phases(R, o) };
}
function phases(R, o) {
  const p = [],
    add = (k, a, b, r) => {
      if (b - a > 0.5) p.push({ k, a, b, r, i: r.l.i });
    };
  o.forEach((r, i) => {
    const l = r.l,
      X = l.X,
      Y = l.Y;
    if (i) {
      const d = o[i - 1].dock,
        s = Math.min(r.L, d + (X.stay || 0));
      add("load", d, s, r);
      add("wait", s, r.L, r);
    }
    if (l.kind == "hop") return add("trip", r.L, r.dock, r);
    const a = r.L + X.up;
    add("up", r.L, a, r);
    add("circ", a, r.G, r);
    const t = l.in ? l.in.t : r.way ? r.way.T + r.E - r.way.at : r.near ? r.near.T : 0;
    add("trip", r.G + (r.after ? r.after.T : 0), r.E - t, r);
    add(r.near ? "past" : "in", r.E - t, r.E + (r.near ? t : 0), r);
    const e = r.dock - Y.dn;
    add("circ2", r.E, e, r);
    add("down", e, r.dock, r);
  });
  return p;
}
function runsNew(R0, N = 12) {
  const o = [],
    R = R0.best || R0;
  let d = R0.end0,
    g = -1;
  for (let i = 0; i < 40 * N && o.length < N; i++) {
    const r = runNew(R, d, g);
    if (!r) break;
    // a ship that leaves later and still comes home with the one before, because both wait for the same later window, replaces it
    while (o.length && r.end < o[o.length - 1].end + 60) o.pop();
    o.push(r);
    d = r.end;
    g = -1;
    if (R.wi >= 0 && r.end - r.L > R.legs[R.wi].c.P) {
      // a ship that waits long for a later window: the ones that leave a little after it wait for the same window, so go on near
      // the last of them
      const w = r.ph.reduce((a, p) => (p.k == "wait" && p.i > R.wi ? Math.max(a, p.b - p.a) : a), 0);
      d = r.L + 1 + (w > 3 * R.legs[R.wi].c.P ? 0.8 * w : 0);
      // past the 1 s that crossGen allows, or the same launch window comes back
      g = r.o[R.wi].G + 60;
    }
  }
  R0.over = o.some((r, i) => i && r.L < o[i - 1].end - 1);
  return o;
}
// a long trip that today's game does not aim: its target is somewhere else when the ship gets there
function lost(l, F, sh) {
  const c = l.c;
  if (l.kind != "cross") return false;
  if (l !== F && (c.m1 || c.m2)) return true;
  if (c.turn) return l !== F && !(F.c.turn && [c.k1, c.k2].sort().join() == [F.c.k1, F.c.k2].sort().join());
  const m = c.k1 || c.k2;
  return Math.abs(near(sh, O[m].T)) > O[m].soi / ((TAU * O[m].a) / O[m].T);
}
// ---- what the game does today: checked against real flights in lanes.js
// from a station: whole laps of A, then laps of the trip (B in place), then a shorter or longer stay and laps on the way to C
function oldLadder({ TA, TB, tolB, lap, due, b0 = 0, nx }) {
  const k0 = Math.ceil(due / TA - 1e-9);
  let b = null;
  for (let k = k0; k * TA <= due + 43200 || k == k0; k++) {
    if (b && k * TA >= b.at) break;
    for (let n = 0; n <= 30; n++) {
      const at = k * TA + n * lap;
      if (b && at >= b.at) break;
      const e = near(at - b0, TB);
      if (Math.abs(e) <= tolB) {
        b = { at, L: k * TA, n, e };
        break;
      }
    }
  }
  if (!b) return null;
  b.st = b.co = 0;
  if (nx) {
    let c = null;
    for (let d = -nx.m; d <= 1024; d++) {
      if (c && d * TB > c.w) break;
      for (let q = 0; q <= 30; q++) {
        const w = d * TB + q * nx.lap;
        if (c && w >= c.w) break;
        const e = near(b.at + w - (nx.b0 || 0), nx.T);
        if (Math.abs(e) <= nx.tol) {
          c = { w, d, q, e };
          break;
        }
      }
    }
    if (c) {
      b.st = c.d;
      b.co = c.q;
      b.e2 = c.e;
    } else b.lost = true;
  }
  return b;
}
// from the ground: whole turns of the planet, and p more or fewer parking laps; every place must fit by itself. still: the parking laps come after it
// no turn in 4,096 fits: the game takes the one with the smallest worst miss, but only where a station (st) is in place
function oldGround({ day, due, fits, lap = 0, lo = 0, hi = 0 }) {
  let k = Math.ceil(due / day - 1e-9),
    b = null;
  for (let z = 0; z < 4096; z++, k++)
    for (let p = lo; p <= hi; p++) {
      let w = 0,
        ok = true,
        st = true;
      for (const f of fits) {
        const e = Math.abs(near(k * day + (f.still ? 0 : p * lap) - (f.b || 0), f.T));
        if (e > w) w = e;
        if (e > f.tol) {
          ok = false;
          if (f.st) st = false;
        }
      }
      if (ok) return { L: k * day, k, p };
      if (st && (!b || w < b.w)) b = { L: k * day, k, p, w, near: true };
    }
  return b;
}
// to another planet: one launch per window, then a wait far out from the planet until the place there fits
function oldPlanet({ syn, span, due, day }) {
  const P = syn * Math.max(1, Math.ceil(span / syn));
  let j = Math.max(1, Math.ceil(due / P - 1e-9)),
    L = j * P;
  if (day) L = Math.round(L / day) * day;
  if (L < due - 1) L += day || P;
  return L;
}
const oldHold = (shift, T, Tb) => mod(-shift + (Tb ? (T * shift) / Tb : 0), T);
// Between two stations round one body today's game circles as the ideal view does, and circles again on the leg to a
// third station. Every place after those two is flown as recorded.
function oldCircling(R, d) {
  const o = [];
  let on = true;
  R.legs.forEach((l, i) => {
    on = on && i < 2 && l.kind == "same" && !l.X.g && !l.Y.g;
    const pd = i ? o[i - 1].dock : d,
      sh = i ? pd - R.legs[i - 1].e0 : 0;
    let r = on ? fly(l, i ? pd + (l.X.stay || 0) : pd) : null;
    if (!r) {
      const up = l.kind == "hop" ? 0 : l.X.up,
        dn = l.kind == "hop" ? 0 : l.Y.dn;
      r = { l, due: 0, x: 0, n: 0, nb: 0, L: l.s0 + sh, G: l.s0 + sh + up, dock: l.e0 + sh };
      r.E = l.kind == "cross" ? l.E0 + sh : r.dock - dn;
    }
    const T = l.Y.o.T,
      e = near(r.dock - l.e0, T);
    r.off = (Math.abs(e) / T) * 360;
    r.miss = lost(l, null, sh)
      ? 1e9
      : l.kind != "hop" && r.off > (l.Y.g ? 5.01 : 3.01)
        ? ((Math.abs(e) * TAU) / T) * (l.Y.g ? O[l.Y.b].R * Math.cos(l.Y.lat * RAD) : l.Y.o.r)
        : 0;
    o.push(r);
  });
  return o;
}
// From the ground to the one station of a route that never leaves its planet: the whole recorded flight is turned with the
// planet and leaves whenever the station passes. A stop on the ground on the way is cut short, and such a route keeps its windows.
function oldTurned(R) {
  const P = R.P,
    A = P[0].o,
    st = P.filter((p) => !p.g).map((p) => p.o);
  if (
    !P[0].g ||
    !st.length ||
    P.some((p, i) => p.b != P[0].b || (i && i < P.length - 1 && p.g)) ||
    new Set(st).size > 1
  )
    return 0;
  const q = Math.abs(1 / A.T - 1 / st[0].T);
  return q * A.T < 1e-7 ? 0 : 1 / q;
}
function runsOld(R, N = 12) {
  const o = [],
    l0 = R.legs[0],
    F = R.legs[R.cr],
    span = R.end0 - l0.s0,
    X = l0.X,
    ti = R.P.findIndex((s, i) => i && !s.g && s.o != X.o && s.b == X.b),
    tl = ti > 0 && R.cr < 0 ? R.legs[ti - 1] : null;
  let d = R.end0;
  const lap = per(O[X.b].mu, O[X.b].R + O[X.b].lo * 1e3),
    anyOrbit = R.legs.some((l) => l.kind != "hop"),
    parked = R.legs.find((l) => l.kind != "hop");
  const circles = R.cr < 0 && l0.kind == "same" && !X.g && !l0.Y.g;
  const pass = oldTurned(R);
  for (let i = 0; i < N; i++) {
    if (pass) {
      const sh = Math.ceil((d - l0.s0) / pass - 1e-9) * pass,
        r = pack(
          R,
          R.legs.map((l) => ({
            l,
            L: l.s0 + sh,
            G: l.s0 + sh + (l.kind == "hop" ? 0 : l.X.up) + (l.w || 0),
            dock: l.e0 + sh,
            n: Math.round((l.w || 0) / lap),
            Tp: lap,
            nb: 0,
            x: 0,
            miss: 0,
            E: l.e0 + sh - (l.kind == "hop" ? 0 : l.Y.dn),
          })),
        );
      r.old = true;
      o.push(r);
      d = r.end;
      continue;
    }
    if (circles) {
      const r = pack(R, oldCircling(R, d));
      r.old = true;
      o.push(r);
      d = r.end;
      continue;
    }
    let nf = false,
      L = null,
      ex = 0,
      at = null,
      st = 0,
      co = 0,
      cl = null,
      hold = 0,
      hl = 0;
    const due = d - l0.s0;
    if (F) {
      const c = F.c,
        Y = F.Y;
      at = parked;
      if (c.turn && c.anc == "Sun") {
        L = oldPlanet({ syn: c.syn, span, due, day: X.g && X.o.T });
        // aimed at the planet, then a wait at its edge: for its moon, else for the place on or round it
        hold = c.m2 ? mod(-L, O[c.m2].T) : c.k2 && !(Y.g && locked(Y.b)) ? oldHold(L, Y.o.T, Y.g && O[c.k2].T) : 0;
      } else {
        // the moon back at its recorded place; between two moons both of them
        const ms = [c.k1, c.k2].filter(Boolean),
          fits = ms.map((m) => ({ T: O[m].T, tol: (O[m].soi * O[m].T) / (TAU * O[m].a), still: 1 })),
          tm = fits[0].T;
        R.P.forEach((p, z) => {
          if (z && p.g && !(X.g && p.b == X.b) && !fits.some((f) => f.g == p.b))
            fits.push({ T: p.o.T, tol: p.o.T / 72, g: p.b });
        });
        const st1 = R.P.find((p, z) => z && !p.g && p.o != X.o);
        if (st1 && !(st1.b == X.b && !X.g)) fits.push({ T: st1.o.T, tol: st1.o.T / 120, st: 1 });
        const wl = st1 === Y && c.k2 ? Math.min(1.37 * st1.o.T, c.lb[1]) : 0;
        if (X.g) {
          const r = oldGround({ day: X.o.T, due, fits, lap: wl, hi: wl ? 10 : 0 });
          if (!r) break;
          L = r.L;
          nf = r.near;
          hold = r.p * wl;
          hl = r.p;
        } else {
          const t0 = fits[0].tol,
            w = fits.length > 1 ? t0 : 0,
            sp = Math.max(10, Math.min(...fits.map((f) => f.tol)) / 2);
          let miss = Infinity,
            by = null;
          for (let k = Math.ceil(due / tm - 1e-9), z = 0; z < 4096 && L == null; z++, k++)
            for (let u = -w; u <= w; u += sp) {
              const s = k * tm + u;
              if (s < due - 1) continue;
              // nothing in 4,096 fits: the one with the smallest worst miss, as oldGround does
              let e = 0,
                ok = true,
                st = true;
              for (const f of fits) {
                const g = Math.abs(near(s, f.T));
                if (g > e) e = g;
                if (g > f.tol) {
                  ok = false;
                  if (f.st) st = false;
                }
              }
              if (ok) {
                L = s;
                break;
              }
              if (st && e < miss) {
                miss = e;
                by = s;
              }
            }
          if (L == null) {
            if (by == null) break;
            L = by;
            nf = true;
          }
        }
      }
    } else if (tl) {
      const T = tl.Y.o.T,
        tol = T / 120;
      at = tl;
      if (X.g) {
        const r = oldGround({ day: X.o.T, due, fits: [{ T, tol, st: 1 }], lap, lo: Math.min(0, 1 - tl.w / lap), hi: 10 });
        if (!r) break;
        L = r.L;
        nf = r.near;
        ex = r.p * lap;
      } else {
        const nx = R.legs[ti],
          z = nx && nx.Y,
          q =
            z && nx.kind == "same" && !z.g
              ? { T: z.o.T, tol: z.o.T / 120, m: Math.floor(Math.max(0, nx.s0 - tl.e0) / T), lap: nx.c.Tt }
              : null,
          b = oldLadder({ TA: X.o.T, TB: T, tolB: tol, lap: tl.c.Tt, due, nx: q });
        if (b) {
          L = b.L;
          ex = b.n * tl.c.Tt;
          st = b.st * T;
          co = b.co * (q ? q.lap : 0);
          cl = q && nx;
        } else {
          const Tm = Math.ceil(due / T - 1e-9) * T;
          L = Tm;
        }
      }
    } else if (!X.g && R.legs.some((l) => l.Y.g)) {
      // from a station to the ground below it: the station back at its recorded place, and the ground within 5 degrees
      const T = rot(X.b),
        r = oldGround({ day: X.o.T, due, fits: [{ T, tol: T / 72 }] });
      L = r.L;
      nf = r.near;
    } else L = X.g && !anyOrbit ? due : Math.ceil(due / X.o.T - 1e-9) * X.o.T;
    let sh = L;
    const lab = (r, x, Tp) => {
      if (x > 0) {
        r.G += x;
        r.n = Math.max(1, Math.round(x / Tp));
        r.Tp = x / r.n;
        sh += x;
      }
    };
    const q = R.legs.map((l) => {
      const r = { l, x: 0, n: 0, nb: 0, due: 0 };
      r.L = l.s0 + sh;
      r.G = r.L + (l.kind == "hop" ? 0 : l.X.up);
      if (l.w) {
        r.G += l.w + ex;
        r.n = Math.round((l.w + ex) / lap);
        r.Tp = lap;
        sh += ex;
      } else if (l === at) lab(r, ex, X.g ? lap : l.c.Tt);
      if (l === cl) lab(r, co, l.c.Tt);
      // down to the launch body after changed laps: round its last orbit until its place is under it again, less than a lap
      const down = X.g && tl && l !== tl && l.kind == "same" && !l.X.g && l.Y.g && l.Y.b == X.b && !!ex;
      if (down) lab(r, mod(ex / X.o.T, 1) / (1 / l.c.Tt - 1 / X.o.T), l.c.Tt);
      r.E = l.kind == "cross" ? l.E0 + sh : l.e0 + sh - (l.kind == "hop" ? 0 : l.Y.dn);
      if (l === F && hold > 1) {
        r.nb = hl || 1;
        r.Tb = hold / r.nb;
        r.hold = !hl;
        sh += hold;
      }
      r.dock = l.e0 + sh;
      const T = l.Y.o.T,
        e = near(r.dock - l.e0, T);
      r.off = (Math.abs(e) / T) * 360;
      const aim = l === F && hold > 1 && !(l.c.m2 && !l.Y.g);
      r.miss = lost(l, F, sh)
        ? 1e9
        : l.kind == "hop" || aim || down
          ? 0
          : r.off > (l.Y.g ? 5.01 : 3.01)
            ? ((Math.abs(e) * TAU) / T) * (l.Y.g ? O[l.Y.b].R * Math.cos(l.Y.lat * RAD) : l.Y.o.r)
            : 0;
      if (l === tl) sh += st;
      if (l === l0) {
        const u = near(r.L - l.s0, X.o.T);
        r.miss0 =
          (Math.abs(u) / X.o.T) * 360 > 3.01 && l.kind != "hop"
            ? ((Math.abs(u) * TAU) / X.o.T) * (X.g ? O[X.b].R : X.o.r)
            : 0;
      }
      // a trip from a moon to another planet leaves where the moon was
      if (l === F && l.c.anc == "Sun" && l.c.m1) {
        const m = O[l.c.m1],
          u = (Math.abs(near(r.L - l.s0, m.T)) * TAU * m.a) / m.T;
        if (u > m.soi) r.miss0 = u;
      }
      return r;
    });
    const r = pack(R, q);
    r.old = true;
    r.near = nf;
    o.push(r);
    d = r.end;
  }
  return o;
}
