// ---- whole routes: takeoff, stops, landing. One recorded flight, then the runs that repeat it.
// stop: {b, g: on the ground, h km, lat, lon, stay s}
// wl, only at the start: the laps this recording waited in a low orbit before it flew up to a station round the same body.
const keyOf = (s) => (s.g ? `${s.b} g ${s.lat} ${s.lon}` : `${s.b} o ${s.h}`);
// the part of a lap that is left to go; what is a hair short of a whole lap is there already
const part = (f) => {
  const a = mod(f, TAU);
  return TAU - a < 1e-6 ? 0 : a;
};
// seconds until an angle that is f now, and changes by d a second, is 0
const until = (f, d) => mod(d > 0 ? -f : f, TAU) / Math.abs(d);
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
          T: s.g ? rot(s.b) : per(q.mu, r), // seconds for one lap
          w: s.g ? q.w : TAU / per(q.mu, r), // radians per second, less than 0 for ground that turns backwards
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
  const ang = (o, t) => (o.th == null ? (o.th = ((o.no * 137.5) % 360) * RAD) : o.th) + o.w * t,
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
          wx = X.o.w,
          wy = Y.o.w;
        l.s0 = t;
        if (Y.o.th == null) Y.o.th = ang(X.o, t) + C - wy * (t + l.off + l.w);
        else if (Math.abs(wx - wy) > 1e-9) {
          const f = ang(X.o, t) + C - ang(Y.o, t + l.off),
            d = wx - wy;
          l.s0 = t + until(f, d);
        }
        l.e0 = l.s0 + l.off + l.w;
        l.x = { ...c, TA: X.o.T, TB: Y.o.T, tau: l.off };
      }
    } else {
      const star = (p) => (O[p.b].par ? undefined : ang(p.o, 0)), // on its way round the Sun a station is a body of the trip itself
        c = cross(X.b, X.o.h, Y.b, Y.o.h, star(X), star(Y));
      l.kind = "cross";
      l.c = c;
      if (Y.past) l.past = Y.past;
      if (Y.tour) l.tour = TOURS[Y.tour];
      if (deep(l)) {
        const r = moonsMoon(l, t);
        if (!r) return null;
        l.s0 = r.L;
        l.e0 = r.dock;
        l.G0 = r.G;
        l.E0 = r.E;
      } else if (!c.turn) {
        let g = t + X.up;
        const e = g + c.tau;
        if (!c.k1) {
          const f = ang(X.o, t) + X.sw + Math.PI - c.a2 - c.w2 * e,
            q = (X.o.quarter * 2) / Math.PI;
          if (X.g && Math.abs(X.o.w / c.w2 - 1) < CREEP) {
            const w = mod(-f, TAU) / (1 - c.w2 * q);
            X.sw += w;
            X.up += w * q;
            g += w * q;
          } else g += until(f, X.o.w - c.w2);
        } else if (Y.o.th == null) Y.o.th = c.a1 + c.w1 * g + Math.PI + Y.sd - Y.o.w * (e + Y.dn);
        else {
          const f = ang(Y.o, e + Y.dn) - Y.sd - c.a1 - c.w1 * g - Math.PI,
            q = (Y.o.quarter * 2) / Math.PI;
          if (Y.g && Math.abs(Y.o.w / c.w1 - 1) < CREEP) {
            const w = mod(f, TAU) / (1 - Y.o.w * q);
            Y.sd += w;
            Y.dn += w * q;
          } else g += until(f, Y.o.w - c.w1);
        }
        c.W0 = g;
      }
      if (!deep(l)) {
        const r = crossGen(c, t, { up: X.up, dn: Y.dn, before: () => NO, after: () => NO });
        if (!r) return null;
        l.s0 = r.L;
        l.e0 = r.dock;
        l.G0 = r.G;
        l.E0 = r.E;
      }
      asThen(c.C1, l.G0);
      asThen(c.C2, l.E0);
      c.done = null; // the moons are timed by this flight from here on
      if (l.tour) {
        const z = l.tour.rec;
        l.s0 = (l.G0 = z[0]) - X.up;
        l.e0 = (l.E0 = z[z.length - 1]) + Y.dn;
      }
    }
    legs.push(l);
    t = l.e0 + (P[i + 1].stay || 0);
  }
  for (const k in ob) ang(ob[k], 0);
  const cr = legs.findIndex((l) => l.kind == "cross");
  const R = { P, legs, ob: Object.values(ob), ang, cr, end0: legs[legs.length - 1].e0 };
  // the same stations, met by a flight that goes up at once
  if (wl) R.best = build(stops, back, 0, Object.fromEntries(R.ob.map((o) => [o.key, o.th])));
  return R;
}
// Which legs are flown on a turned path: the whole leg is turned round the axis of its planet to where the moon, or the
// ground, is now. A trip between a planet and its own moon, when that moon is not steep (bodies.js) or the ship comes from it;
// and a trip round one body with an end on the ground. Two stations round one body circle instead (the 2% rule).
// To a steep moon (tilts) the ship moves into the moon's plane on the way, and the page takes the fuel for that from the real tilt.
// the ground at this end (l.X or l.Y) always stands the same way to the path: its body shows one side to the planet that the
// path comes from or goes to. The same ground seen from that body's own moon turns like any other.
const faces = (l, s) => !!(s.g && locked(s.b) && (s == l.X ? l.c.k1 : l.c.k2));
// the place at this end never has to be waited for: such ground; a mother ship, which is wherever the ship arrives; an orbit
// where nobody is; and a station on its way round the Sun, which is one of the two bodies of the trip itself
const clockless = (l, s) => faces(l, s) || (s == l.Y && !!s.own) || !s.o.no || !O[s.b].par;
// ---- the laps at the two ends of a trip between two bodies
// The side on which a ship leaves a body, or comes to it, turns with that body on its way round (its planet, for a trip to or
// from its own moon). So at every launch the path starts and ends on the same side as in the recorded flight, and this is the angle
// at which the ship has to stand there at t.
const heading = (l, s, t) => {
  const m = O[s.b == l.c.anc ? l.c.k1 || l.c.k2 : s.b];
  return s == l.X ? l.ang(s.o, l.s0) + s.sw + (TAU * (t - l.G0)) / m.T : l.ang(s.o, l.e0) - s.sd + (TAU * (t - l.E0)) / m.T;
};
// Before a path that begins at G. From the ground: up at any time, then less than one lap of the low orbit, less the way the
// ground turns meanwhile. From a station: laps of any length that is free, until the ship is back where it left.
function before(l, G) {
  const { X, c } = l,
    a = heading(l, X, G);
  if (clockless(l, X)) return NO;
  if (!X.g) return fit(X.o.T, c.la[0], c.la[1], (l.ang(X.o, G) - a) / X.o.w);
  const p = park(X.b, X.o.r, G, a);
  return { w: part(a - X.sw - l.ang(X.o, G - X.up)) / (p.w - X.o.w), n: 0, Tp: p.T, at: p.at };
}
// after a path that ends at E, the same: down to the ground within one lap, or laps until the station comes round
function after(l, E) {
  const { Y, c } = l,
    a = heading(l, Y, E);
  if (clockless(l, Y)) return NO;
  if (!Y.g) return fit(Y.o.T, c.lb[0], c.lb[1], (a - l.ang(Y.o, E)) / Y.o.w);
  const p = park(Y.b, Y.o.r, E, a);
  return { w: part(l.ang(Y.o, E + Y.dn) - Y.sd - a) / (p.w - Y.o.w), n: 1, Tp: p.T, at: p.at };
}
// the ends of a trip for crossGen, with laps or without
const sides = (l, D = true, A = true) => ({ up: l.X.up, dn: l.Y.dn, before: (G) => (D ? before(l, G) : NO), after: (E) => (A ? after(l, E) : NO) });
const own = (l) => l.kind == "cross" && !l.c.turn, // between a planet and what goes round it: no launch window
  tilt = (l) => (own(l) && O[l.c.k1 || l.c.k2].steep) || null,
  tilts = (l) => !!tilt(l) && !l.c.k1,
  turns = (l) => (l.kind == "same" ? !!(l.X.g || l.Y.g) : own(l) && !tilts(l)),
  // between a planet and a moon of its moon, or further down
  deep = (l) => own(l) && !!(l.c.m1 || l.c.m2);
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
    fix = (s) => faces(l, s);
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
  if (own(l) && !deep(l)) return { dep: [tilts(l), true], arr: [!fix(Y), !fix(Y)] };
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
const canVia = (l) => l.kind == "cross" && !l.past && !l.tour && l.c.turn && !O[l.c.anc].par && !!l.c.m2;
// a low orbit round b on the way, which nobody asked to stop at: a place without a number
const lowOrbit = (b) => {
  const r = O[b].R + O[b].lo * 1e3,
    T = per(O[b].mu, r);
  return { b, h: O[b].lo, stay: 0, up: 0, dn: 0, sw: 0, sd: 0, o: { b, h: O[b].lo, r, T, w: TAU / T, th: 0, no: 0 } };
};
// a ship in the low orbit of X from `a` on, first at the angle f0
function park(b, r, a, f0) {
  const T = per(O[b].mu, r);
  return { T, w: TAU / T, at: (t) => f0 + (TAU * (t - a)) / T };
}
// The most that aiming a path between two planets, or two moons, may cost more than the path with the orbits (m/s). Above it
// the orbit is flown after all.
const AIM = 100;
// ---- between a planet and what goes round it: no launch window, the whole path is turned to where the moon is.
// The parts that every such trip is made of. D: the ship circles before it leaves, from `due` on.
function ownTrip(l, due, D) {
  const { X, Y, c } = l,
    m = O[c.k1 || c.k2],
    wm = TAU / m.T,
    moon = (t) => m.l0 + wm * t,
    a = due + X.up,
    f0 = l.ang(X.o, due) + X.sw,
    p = D ? park(X.b, X.o.r, a, f0) : null,
    span = (w) => Math.min(0.1 * c.tau, 0.6 / Math.abs(w)),
    N = 2000;
  return {
    moon,
    wm,
    a,
    f0,
    p,
    // Straight to the target: a path a little faster or slower than the flown one, so that the target is there on arrival. To
    // the moon: arrive(z) are the moments when the target is in place there.
    toMoon(arrive) {
      const g1 = D ? p.at : (t) => l.ang(X.o, t - X.up) + X.sw,
        w = D ? p.w : X.o.w;
      for (let z = 0; z < N; z++) {
        const E = arrive(z),
          g = E - c.tau + near(moon(E) - Math.PI - g1(E - c.tau), TAU) / w;
        // best looks at most two spans further: too early for this ship
        if (Math.abs(g - E + c.tau) > 0.3 * c.tau || g + 2 * span(w) < a - 1) continue;
        const [G, x] = best((t) => costOf(c, moon(E) - g1(t), E - t), g, span(w));
        if (G >= a - 0.5 && x <= c.max) return { L: D ? due : G - X.up, G, E, x };
      }
      return null;
    },
    // from the moon: leave(z) are the moments when the ship can set off
    fromMoon(leave) {
      const g2 = (t) => l.ang(Y.o, t + Y.dn) - Y.sd,
        w = Y.o.w;
      for (let z = 0; z < N; z++) {
        const g = leave(z),
          e = g + c.tau + near(moon(g) + Math.PI - g2(g + c.tau), TAU) / w;
        if (Math.abs(e - g - c.tau) > 0.3 * c.tau) continue;
        const [E, x] = best((t) => costOf(c, g2(t) - moon(g), t - g), e, span(w));
        if (x <= c.max) return { L: D ? due : g - X.up, G: g, E, x };
      }
      return null;
    },
    // the flight in the form that fly gives back, with the fuel for the change of plane
    out: (r) => ({
      n: 0,
      Tp: D ? p.T : 0,
      nb: 0,
      ok: true,
      ...(D ? { at: p.at } : {}),
      ...r,
      x: (r.x || 0) + (tilt(l) ? wayTilt(l, moon(c.k2 ? r.E : r.G) - tilt(l).lan) : 0),
    }),
  };
}
// A trip between a planet and its own moon. Without a departure orbit it is a turned leg: it leaves when its start stands to
// the moon as in the flight. With one it leaves at once and circles until it does. The way up to a tilted moon moves into the
// moon's plane on the way, so the moon can be met anywhere on its orbit, and the way back does the same.
function ownMoon(l, due, D, A) {
  const { X, Y, c } = l,
    { moon, wm, a, f0, p, toMoon, fromMoon, out } = ownTrip(l, due, D),
    q = Math.abs(X.o.w - wm),
    S = q / wm < 1e-5 ? 0 : TAU / q;
  // its start hardly ever comes back under the way to the moon: it circles instead
  if (!D && S > LONG) return tag(ownMoon(l, due, true, A), "dep");
  const lap = D ? TAU / (p.w - wm) : 0,
    L = D ? due : S ? l.s0 + Math.ceil((due - l.s0) / S - 1e-9) * S : due,
    G = D ? a + (part(l.ang(X.o, l.s0) + X.sw - moon(l.G0) - f0 + moon(a)) / TAU) * lap : L + X.up;
  if (A || faces(l, Y)) {
    const E = G + c.tau,
      b = after(l, E);
    return out({ L, G, E, dock: E + b.w + Y.dn, nb: b.n, Tb: b.Tp, ...(b.at ? { at2: b.at } : {}) });
  }
  let r;
  if (c.k2) {
    const S2 = TAU / Math.abs(Y.o.w - wm),
      k = Math.ceil((a + 0.7 * c.tau - l.E0) / S2);
    r = toMoon((z) => l.E0 + (k + z) * S2);
  } else r = fromMoon((z) => G + z * (D ? lap : S || 600));
  return r && out({ ...r, dock: r.E + Y.dn, aim: true });
}
// A trip between a planet and a moon of its moon, or further down (deep): the path is turned to the outer moon as above, and it
// leaves, or arrives, when the inner one is in place there. At that end the ship circles until its station comes round, or it
// lands. Without D and A it is the recorded flight itself (build).
function moonsMoon(l, due, D, A) {
  const { X, Y, c } = l,
    rec = l.G0 == null,
    { moon, wm, a, toMoon, fromMoon, out } = ownTrip(l, due, D && !!c.m2),
    C = c.m1 ? c.C1 : c.C2,
    { p, T } = outer(C),
    // the moments from t on when the inner moons are in place
    inPlace = (t) => {
      const k = Math.floor((t - p) / T);
      return (z) => settle(C, p + (k + z) * T);
    };
  if (c.m2) {
    const r = toMoon(inPlace(a + 0.7 * c.tau));
    if (!r) return null;
    if (rec || !A || faces(l, Y)) {
      const o = { ...r, dock: r.E + Y.dn, aim: true };
      return out(rec || faces(l, Y) ? o : { ...o, bend: corner(l, o) });
    }
    const b = after(l, r.E);
    return out({ ...r, dock: r.E + b.w + Y.dn, nb: b.n, Tb: b.Tp, ...(b.at ? { at2: b.at } : {}), aim: true });
  }
  const leave = inPlace(a);
  for (let z = 0; z < 400; z++) {
    const G = leave(z),
      s = rec ? NO : before(l, G),
      L = G - X.up - s.w,
      E = G + c.tau;
    if (L < due - 0.5) continue;
    if (rec) {
      // the first ship to come here puts the station where it needs it; else it waits for it
      if (Y.o.th == null) Y.o.th = moon(G) + Math.PI + Y.sd - Y.o.w * (E + Y.dn);
      return { L, G, E, dock: E + until(l.ang(Y.o, E + Y.dn) - Y.sd - moon(G) - Math.PI, Y.o.w) + Y.dn };
    }
    const o = { L, G, n: s.n, Tp: s.Tp, ...(s.at ? { at: s.at } : {}) };
    if (A) {
      const b = after(l, E);
      return out({ ...o, E, dock: E + b.w + Y.dn, nb: b.n, Tb: b.Tp, ...(b.at ? { at2: b.at } : {}) });
    }
    const r = fromMoon((i) => (i ? NaN : G));
    if (r) return out({ ...r, ...o, dock: r.E + Y.dn, aim: true });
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
      d = p.w - Y.o.w,
      w = mod((l.ang(Y.o, a + c.tau) - Math.PI - f0) * Math.sign(d), TAU) / Math.abs(d);
    if (!(w < 100 * KD)) return null;
    return { L: due, G: a + w, dock: a + w + c.tau, n: 0, Tp: p.T, nb: 0, x: 0, at: p.at, ok: true };
  }
  const E = a + c.tau,
    p = park(Y.b, Y.o.r, E, f0 + Math.PI),
    e = E + mod(l.ang(Y.o, E + Y.dn) - Y.sd - f0 - Math.PI, TAU) / (p.w - Y.o.w);
  return { L: due, G: a, E, dock: e + Y.dn, n: 0, Tp: 0, nb: 1, Tb: p.T, x: 0, at2: p.at, ok: true };
}
// ---- a trip between two planets, or two moons: a new path for each window
// An end without laps has to be in place at the very moment when the path leaves it or comes to it. It stands so once for every
// turn against the side of the ship, so it is one more clock beside those of the moons (clocks, in model.js), and the innermost one.
const clock = (l, s, t) => (clockless(l, s) ? [] : [{ T: TAU / Math.abs(s.o.w - TAU / O[s.b].T), p: t }]);
// the trip with the clocks of the ends that have no laps
function timed(l, D, A) {
  const k = +D + 2 * A,
    { c } = l;
  if (!l.timed) l.timed = [];
  if (!l.timed[k]) {
    const C1 = [...(D ? [] : clock(l, l.X, l.G0)), ...c.C1],
      C2 = [...(A ? [] : clock(l, l.Y, l.E0)), ...c.C2],
      M = (C) => (C.length ? outer(C).T : 0);
    l.timed[k] = k == 3 ? c : { ...c, C1, C2, M1: M(C1), M2: M(C2), done: null, tries: null };
  }
  return l.timed[k];
}
// Aiming at a place on the ground may cost AIM more than the path with both orbits. Above that a landing turns the recorded
// way in to its place, which leaves a corner at the edge of the target's space (bend, degrees; above 90 the icon jumps there), and a launch
// gets its orbit after all. A landing on a moon that has to be in place itself is always turned. A station or a moon cannot be
// turned to another place, so it has no limit.
function turnTrip(l, due, D, A) {
  const far = (s) => s.g && !clockless(l, s),
    go = (d, a, bend) => {
      const c = timed(l, d, a || bend),
        x = sides(l, d, a);
      return rare(c, due, x) || crossGen(c, due, x);
    },
    r0 = go(true, true);
  if (!r0) return null;
  const dep = !D && far(l.X),
    arr = !A && far(l.Y);
  for (const [d, bend] of [[D, false], [true, false], [D, true], [true, true]]) {
    if ((d != D && !dep) || (bend ? !arr : arr && l.c.m2)) continue;
    const r = go(d, A, bend);
    if (!r || ((dep || arr) && !(r.x <= r0.x + AIM))) continue;
    return tag(bend ? { ...r, bend: corner(l, r) } : r, d != D && "dep");
  }
  return tag(r0, D ? "arr" : A ? "dep" : "both");
}
// To a moon of another planet by a low orbit round that planet: two trips in one. The first one no longer has to meet the
// moon, and the ship circles the planet until the moon is in the right place. The recorded flight had that orbit, so it costs
// nothing extra.
function byPlanet(l, due) {
  const { X, Y, c, i, ang } = l;
  if (!l.v) {
    const V = lowOrbit(c.k2),
      t = { i, ang, kind: "cross", s0: l.s0, G0: l.G0, e0: l.e0, E0: l.E0 };
    l.v = [
      { ...t, X, Y: V, c: cross(X.b, X.o.h, V.b, V.h) },
      { ...t, X: V, Y, c: cross(V.b, V.h, Y.b, Y.o.h) },
    ];
    // the same moons in place as on the whole trip
    l.v[0].c.C1 = c.C1;
    l.v[1].c.C2 = c.C2.slice(0, l.v[1].c.C2.length);
  }
  const [u, v] = l.v,
    A = on(l, "arr"),
    r = turnTrip(u, due, on(l, "dep"), true);
  if (!r) return null;
  const a = r.dock;
  let o;
  if (deep(v)) o = moonsMoon(v, a, true, A);
  else {
    const m = O[c.k2],
      p = park(v.X.b, v.X.o.r, a, 0),
      G = a + mod(m.l0 + (TAU * (a + v.c.tau)) / m.T - Math.PI, TAU) / (p.w - TAU / m.T),
      E = G + v.c.tau;
    o = flown(a, G, E, { w: 0, n: 0, Tp: p.T, at: p.at }, A ? after(v, E) : NO, Y.dn, 0);
    if (Y.g && !A && !faces(v, Y)) o.bend = corner(l, o);
  }
  return o && [{ ...r, l: u, due }, { ...o, l: v, due: a }];
}
// To a station round a planet by a slingshot past one of its moons (l.past): the moon has to be in place on arrival, so this
// is a trip to that moon and one from it, without a stop. The ship comes in along a hyperbola that touches the moon's orbit
// where the moon is. How the moon bends the path is not worked out: the ship leaves it on the way down to the station.
function bySling(l, due) {
  const m = O[l.past],
    p = O[m.par];
  if (!l.v) {
    const { X, Y, i, ang } = l,
      V = lowOrbit(m.n),
      c = cross(X.b, X.o.h, V.b, V.h),
      at = (c.r1 + c.r2) / 2,
      vi = Math.abs(Math.sqrt(c.mu * (2 / c.r2 - 1 / at)) - Math.sqrt(c.mu / c.r2)),
      e = 1 + (m.a * vi * vi) / p.mu,
      nu = Math.acos(-1 / e);
    // the planet catches up with the ship, so the ship comes in from the planet's front: this fixes where the moon has to be
    outer(c.C2).p = mod((Math.PI / 2 + nu - m.l0 + p.l0) / (TAU / m.T - TAU / p.T), c.M2);
    // the way in from four times the moon's distance
    const a = m.a / (e - 1),
      F = Math.acosh((4 * m.a + a) / (a * e));
    l.in = { e, a, F, t: (e * Math.sinh(F) - F) * Math.sqrt(a ** 3 / p.mu) };
    const t = { i, ang, kind: "cross", s0: l.s0, G0: l.G0, e0: l.e0, E0: l.E0 };
    l.v = [
      { ...t, X, Y: V, c, in: l.in },
      { ...t, X: V, Y, c: cross(V.b, V.h, Y.b, Y.o.h), from: m.n },
    ];
  }
  const [u, v] = l.v,
    r = turnTrip(u, due, true, true);
  if (!r) return null;
  const G = r.dock,
    E = G + v.c.tau,
    w = ((m.l0 + (TAU * G) / m.T + Math.PI - l.ang(v.Y.o, E)) / TAU) * v.Y.o.T,
    b = fit(v.Y.o.T, v.c.lb[0], v.c.lb[1], w);
  return [
    { ...r, l: u, due },
    { ...flown(G, G, E, NO, b, 0, 0), l: v, due: G },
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
    const V = q.slice(1, -1).map(lowOrbit),
      S = [X, ...V, Y];
    l.v = q.slice(1).map((b, k) => ({ i, ang, s0: l.s0, G0: l.G0, e0: l.e0, E0: l.E0, X: S[k], Y: S[k + 1], kind: "cross", c: cross(S[k].b, S[k].h, S[k + 1].b, S[k + 1].h), from: k ? q[k] : null, tour: W }));
  }
  for (const w of W.L) {
    const t = w.t,
      a = before(l, t[0]),
      L = t[0] - X.up - a.w;
    if (L < due - 0.5) continue;
    const m = l.v.map((v, k) => arcOf(v.c, t[k], t[k + 1])),
      o = l.v.map((v, k) => ({ ...flown(k ? t[k] : L, t[k], t[k + 1], k ? NO : a, NO, 0, 0), l: v, due, path: m[k].at }));
    W.fly.forEach((f, k) => {
      o[k].near = passBy(q[k + 1], f, m[k].in, m[k + 1].out, W.by);
      o[k + 1].after = o[k].near;
    });
    const z = o[n - 1];
    if (W.way) {
      const p = O[q[n]];
      z.way = { ...W.way, w: w.w, mu: p.mu, at: z.E, T: hyp(W.way, p.mu, 1.6 * O[W.M[0]].a) };
      z.E = t[2];
    }
    const b = after(l, z.E);
    Object.assign(z, { dock: z.E + b.w + Y.dn, nb: b.n, Tb: b.Tp, tilt: w.c, speed: w.p });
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
// the pass by a planet. f: the recorded speeds in and out, and by how much the planet turned the ship. by: its moons that the
// flight passes too, which have to be in the picture
function passBy(b, f, i, o, by = []) {
  const a = O[b].mu / ((f[0] + f[1]) / 2) ** 2,
    e = 1 / Math.sin(Math.abs(f[2]) / 2),
    s = Math.sign(f[2]),
    far = Math.max(8 * a * (e - 1), ...by.filter((n) => O[n].par == b).map((n) => 2.4 * O[n].a)),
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
// A pair of bodies whose launch window comes less often than every 20 years: a ship that would wait more than 30 years for it takes the
// cheapest path of those 30. Stock: only Jool and Eeloo, 34 years.
const RARE = 20 * KY,
  YEARS = 30 * KY;
function rare(c, due, x) {
  if (!(c.P > RARE)) return null;
  const w = crossGen(c, due, x);
  if (w && w.G - due <= YEARS) return null;
  // a try every half year or so, counted from the window, so that ships that wait together leave together
  const step = c.P / 80;
  let b = null;
  for (let k = Math.ceil((due + 10 * KD - c.W0) / step); c.W0 + k * step <= due + YEARS; k++) {
    const q = tryAt(c, k, c.W0 + k * step);
    if (q.g >= due + 10 * KD && (!b || q.q < b.q)) b = q;
  }
  const a = x.before(b.g);
  return { ...flown(b.g - x.up - a.w, b.g, b.e, a, x.after(b.e), x.dn, b.q), rare: true };
}
// the cheapest path that leaves at g, the k-th try: the same for every ship, so it is worked out once
function tryAt(c, k, g) {
  if (!c.tries) c.tries = new Map();
  let b = c.tries.get(k);
  if (!b) {
    if (c.M1) g = settle(c.C1, g + near(outer(c.C1).p - g, c.M1));
    for (let f = 0.35; f <= 2; f += 0.03) {
      let e = g + f * c.tau;
      if (c.M2) e = settle(c.C2, e + near(outer(c.C2).p - e, c.M2));
      const q = trip(c, g, e);
      if (!b || q < b.q) b = { q, g, e };
    }
    c.tries.set(k, b);
  }
  return b;
}
// One leg flown from `due` on. circle: between two stations round one body the ship may leave as soon as it can and circle; or it may only wait
// docked and turn the whole path. Without it: as today's game does (today.js), which cannot turn the path.
function fly(l, due, circle) {
  let r;
  const D = on(l, "dep"),
    A = on(l, "arr");
  if (l.kind == "hop") r = { L: due, G: due, E: due + l.dur, dock: due + l.dur, n: 0, nb: 0, x: 0 };
  else if (l.kind == "same") {
    const q = Math.abs(l.X.o.w - l.Y.o.w),
      S = q / Math.abs(l.X.o.w) < 1e-7 ? 0 : TAU / q,
      L = l.s0 + Math.ceil((due - l.s0) / (S || 1) - 1e-9) * S,
      pass = () => ({ L: (S ? L : due) - l.s0, dock: (S ? L : due) - l.s0 + l.off, n: 0, Tp: 0, x: 0, ok: true });
    if (turns(l)) {
      r = (D || A) && round(l, due);
      if (r) return { E: r.dock - l.Y.dn, ...r, l, due };
      r = pass();
    } else if ((!D && !A) || circle === false) r = pass();
    else if (D && (A || l.c.pl.length < 2)) r = sameGen(l.x, due - l.s0, l.e0 - l.s0);
    else {
      // circles only beside the first station, or only beside the second one
      const pl = l.x.pl.map((p, i) => ((i ? A : D) ? p : { ...p, la: [1, 0] }));
      r = sameGen({ ...l.x, pl, lim: pl[D ? 0 : 1].la }, due - l.s0, l.e0 - l.s0);
    }
    // the path turned to where the first station is when the second one is right: whichever docks first
    if (circle && (!r || pass().dock < r.dock + 1)) r = pass();
    if (!r) return null;
    r = { nb: 0, ...r, L: r.L + l.s0, dock: r.dock + l.s0 };
    r.G = r.L + l.X.up + r.n * r.Tp;
    r.E = r.nb ? r.G + l.c.tau : r.dock - l.Y.dn;
  } else if (own(l)) {
    r = (deep(l) ? moonsMoon : ownMoon)(l, due, D, A) || tag((deep(l) ? moonsMoon : ownMoon)(l, due, D, true), "arr");
  } else if (l.via) return byPlanet(l, due);
  else if (l.past) return bySling(l, due);
  else if (l.tour) return byTour(l, due);
  else r = turnTrip(l, due, D, A);
  return r && { ...r, l, due };
}
// how far the recorded way in is turned for a landing (degrees), measured from the side the ship comes from, which turns with
// the planet
const corner = (l, r) => 360 * near(((r.dock - l.e0) * l.Y.o.w) / TAU - (r.E - l.E0) / O[l.Y.b].T, 1);
const tag = (r, need) => r && (need ? { ...r, need } : r);

// ---- one ship from start to end, not before `due`. Every trip takes the launch that arrives first. Then, from the last trip back to the
// first one, each leaves as late as it can for the next one to stay the same: nobody waits docked or on the ground for nothing.
const stay = (s) => s.stay || 0;
function runNew(R, due) {
  const t = [due],
    f = [];
  for (const l of R.legs) {
    const q = sailing(l, t[l.i]);
    if (!q) return null;
    f.push(q);
    t.push(q.dock + stay(l.Y));
  }
  for (let i = f.length - 1, by = f[i].dock; i >= 0; i--) {
    const l = R.legs[i];
    f[i] = latest(l, t[i], by, false) || latest(l, t[i], by, true) || f[i];
    by = f[i].L - stay(l.X);
  }
  return pack(R, f.flatMap((q) => q.o));
}
// one trip as a whole, also when it is flown in parts
function sailing(l, due, circle = true) {
  const r = fly(l, due, circle),
    o = r && [].concat(r);
  return o && { o, L: o[0].L, dock: o[o.length - 1].dock };
}
// The last flight of a trip that is there by `by`, or null when the first one from `from` on is not. A later start arrives later, so
// halving the time between the two finds it; only within a lap or so it may arrive sooner, so a few later moments are tried as well.
// Without circling first: where there is time enough, no fuel is spent on it.
function latest(l, from, by, circle) {
  let z = null;
  const go = (d) => {
    const q = sailing(l, d, circle);
    if (!q || q.dock > by + 0.5) return false;
    z = { ...q, L: Math.max(q.L, d) };
    return true;
  };
  if (!go(from)) return null;
  for (let s = 1; z.L + s < by; s *= 3)
    if (go(z.L + s)) {
      for (let hi = by; hi - z.L > 0.5; ) {
        const m = (z.L + hi) / 2;
        if (!go(m)) hi = m;
      }
      s = 1 / 3;
    }
  return { ...z, L: z.o[0].L };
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
// the ship after r for a route that launches at every window: the first one that is not there together with r. Ships that leave a
// little after r wait for the same window on the way.
function following(R, r) {
  const go = (s) => runNew(R, r.L + s),
    other = (q) => !q || Math.abs(q.end - r.end) > 60;
  let lo = 1,
    q = go(lo);
  if (other(q)) return q;
  let hi = 60;
  while (!other((q = go(hi)))) [lo, hi] = [hi, 2 * hi];
  while (hi - lo > 1) {
    const m = (lo + hi) / 2,
      z = go(m);
    if (other(z)) [hi, q] = [m, z];
    else lo = m;
  }
  return q;
}
function runsNew(R0, N = 12) {
  const o = [],
    R = R0.best || R0,
    // a flight between two planets, or two moons, that takes longer than the time between two launch windows: a ship for each of them
    windows = R.legs.some((l) => l.kind == "cross" && l.c.turn);
  for (let r = runNew(R, R0.end0); r && o.length < N; r = windows ? following(R, r) : runNew(R, r.end)) {
    // a ship that leaves later and is there sooner than the one before replaces it
    while (o.length && r.end < o[o.length - 1].end + 60) o.pop();
    o.push(r);
  }
  R0.over = o.some((r, i) => i && r.L < o[i - 1].end - 1);
  return o;
}
