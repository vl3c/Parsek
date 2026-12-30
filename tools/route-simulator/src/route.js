// ---- whole routes: takeoff, stops, landing. One recorded flight, then the runs that repeat it.
// stop: {b, g: on the ground, h km, lat, lon, stay s}
// wl, only at the start: the laps this recording waited in a low orbit before it flew up to a station round the same body.
// How the mission is replayed: "route" is a supply route; "loop" is a looped mission, which never circles for a station, stays one lap of the
// station at a dock in orbit. Only the ideal rules read it. Set it before build().
let REPLAY = "route";
const useReplay = (v) => void (REPLAY = v),
  loops = () => REPLAY == "loop";
const keyOf = (s) => (s.g ? `${s.b} g ${s.lat} ${s.lon}` : `${s.b} o ${s.h}`);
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
        const r = ownTrip(l, t);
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
      if (c.turn && !l.tour) c.tof = l.E0 - l.G0;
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
const facing = (l, s, t) => {
  const { c, X } = l,
    m = O[s.b == c.anc ? c.k1 || c.k2 : s.b];
  // at the planet of a moon: opposite to where that moon is at the other end of the path
  if (own(l) && s.b == c.anc) return m.l0 + Math.PI + (TAU * (t + (s == X ? c.tau : -c.tau))) / m.T;
  return s == X ? place(l, s, l.G0) + (TAU * (t - l.G0)) / m.T : place(l, s, l.E0) + (TAU * (t - l.E0)) / m.T;
};
// where a ship is that comes from the start, or goes down to the target, when the path begins or ends at t
const place = (l, s, t) => (s == l.X ? l.ang(s.o, t - s.up) + s.sw : l.ang(s.o, t + s.dn) - s.sd);
// Before a path that begins at G. From the ground: up at any time, then less than one lap of the low orbit, less the way the
// ground turns meanwhile. From a station: laps of any length that is free, until the ship is back where it left.
function before(l, G) {
  const { X, c } = l,
    a = facing(l, X, G);
  if (clockless(l, X)) return NO;
  if (!X.g) return fit(X.o.T, c.la[0], c.la[1], (l.ang(X.o, G) - a) / X.o.w);
  const p = park(X.b, X.o.r, G, a);
  return { w: part(a - X.sw - l.ang(X.o, G - X.up)) / (p.w - X.o.w), n: 0, Tp: p.T, at: p.at };
}
// after a path that ends at E, the same: down to the ground within one lap, or laps until the station comes round
function after(l, E) {
  const { Y, c } = l,
    a = facing(l, Y, E);
  if (clockless(l, Y)) return NO;
  if (!Y.g) return fit(Y.o.T, c.lb[0], c.lb[1], (a - l.ang(Y.o, E)) / Y.o.w);
  const p = park(Y.b, Y.o.r, E, a);
  return { w: part(l.ang(Y.o, E + Y.dn) - Y.sd - a) / (p.w - Y.o.w), n: 1, Tp: p.T, at: p.at };
}
// the ends of a trip for crossGen, with laps or without
const sides = (l, D = true, A = true) => ({ soon: true, up: l.X.up, dn: l.Y.dn, before: (G) => (D ? before(l, G) : NO), after: (E) => (A ? after(l, E) : NO) });
const own = (l) => l.kind == "cross" && !l.c.turn, // between a planet and what goes round it: no launch window
  // the change of plane on the way: between a planet and a moon that is steep (bodies.js), or between two moons when one of them is.
  // inc: how much; lan: where the two planes cross, seen from the planet
  tilt = (l) => {
    const { c } = l;
    if (l.kind != "cross" || !O[c.anc].par) return null;
    const [a, b] = [c.k1, c.k2].map((k) => (k ? O[k] : null));
    if (!a || !b) return (a || b).steep;
    if (!a.steep && !b.steep) return null;
    const [p, q] = [a, b].map(({ plane: { inc, lan } }) => [Math.sin(inc) * Math.sin(lan), -Math.sin(inc) * Math.cos(lan), Math.cos(inc)]);
    return {
      inc: Math.acos(Math.min(1, p[0] * q[0] + p[1] * q[1] + p[2] * q[2])),
      lan: Math.atan2(p[2] * q[0] - p[0] * q[2], p[1] * q[2] - p[2] * q[1]),
    };
  },
  tilts = (l) => own(l) && !l.c.k1 && !!tilt(l),
  turns = (l) => (l.kind == "same" ? !!(l.X.g || l.Y.g) : own(l) && !tilts(l)),
  // between a planet and a moon of its moon, or further down
  deep = (l) => own(l) && !!(l.c.m1 || l.c.m2);
// What the change of plane costs on a flight (m/s), at its cheapest place on the way. It depends on how far the outer end then is
// from the line where the two planes cross.
function wayTilt(l, r) {
  const t = tilt(l);
  if (!t) return 0;
  const { c } = l,
    [k, at] = c.k2 && (!c.k1 || c.r2 > c.r1) ? [c.k2, r.E] : [c.k1, r.G],
    lo = Math.min(c.r1, c.r2),
    hi = Math.max(c.r1, c.r2),
    e = (hi - lo) / (hi + lo),
    h = Math.sqrt(c.mu / ((2 * lo * hi) / (lo + hi))),
    up = Math.abs(Math.sin(t.inc) * Math.sin(O[k].l0 + (TAU * at) / O[k].T - t.lan));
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
    fix = (s) => faces(l, s),
    NEVER = [false, false],
    of = (dep, arr) => ({ dep: loops() && !X.g ? NEVER : dep, arr: loops() && !Y.g ? NEVER : arr });
  if (l.kind == "hop") return of(NEVER, NEVER);
  // the slingshots are drawn with both orbits only
  if (l.past || l.tour) return of([true, false], [true, false]);
  if (l.kind == "same") {
    // a station at the very height of the low orbit: circling there never brings it nearer
    if (X.g) return of([false, Math.abs(X.o.r / Y.o.r - 1) > 1e-3], NEVER);
    if (Y.g) return of(NEVER, [false, true]);
    const p = c.pl.length > 1;
    return of([true, true], [p, p]);
  }
  if (own(l) && !deep(l)) return of([tilts(l), true], [!fix(Y), !fix(Y)]);
  return of([!fix(X), !fix(X) && !c.m1], [!fix(Y), !fix(Y) && (!c.m2 || Y.g)]);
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
// It grows with the orbit speed at Kerbin, like every limit of the rules that is a speed.
const AIM = () => 100 * GROW;
// ---- between a planet and what goes round it, down to a moon of its moon: no launch window, the whole path is turned to where
// the moon is. What is left to wait for are the clocks of the two ends. With clocks at one end only, the ship leaves when they fit.
// With clocks at both, the end at the moon fits exactly, and the path is flown a little faster or slower for the place at the
// planet (aim): for a route with up to 2% extra fuel, for a loop with up to 5% more or less time, or, when that never fits, with as
// much as it takes (any). D, A: with laps before and after the path. The recorded flight comes from here too when a moon of the moon has to be
// in place (build); l.G0 is not known then.
function ownClocks(l, D, A) {
  const { X, Y, c } = l,
    rec = l.G0 == null,
    M = c.k2 ? Y : X, // the end at the moon
    inner = c.k2 ? c.C2 : c.C1,
    // a start that fits at any time: a low orbit first, for less than a lap, or ground that never moves against the path
    free = X.o.no && (clockless(l, X) || (X.g && D)),
    laps = D && !!c.m1,
    bend = !rec && !A && Y.g && Y == M && !clockless(l, Y) && !!(inner.length || !X.o.no),
    // who can start at any time leaves so that the station is there on arrival. To a tilted moon the ship circles instead (decided).
    soon = free && !Y.g && !tilts(l) && !inner.length,
    K = (s, not) => (not || (rec && (s == M || s == Y)) ? [] : clock(l, s)),
    KX = K(X, free || laps),
    KY = K(Y, clockless(l, Y) || bend || (A && !soon));
  return { M, inner, laps, bend, KX, KY, atM: [...(M == X ? KX : KY), ...inner], KP: M == X ? KY : KX };
}
function ownTrip(l, due, D, A, any) {
  const { X, Y, c } = l,
    rec = l.G0 == null,
    m = O[c.k1 || c.k2],
    moon = (t) => m.l0 + (TAU * t) / m.T,
    P = c.k2 ? X : Y, // the end at the planet
    a = due + X.up,
    { M, laps, bend, KX, KY, atM, KP } = ownClocks(l, D, A);
  // its start comes back under the way to the moon less than once a year: it circles instead
  if (X.g && KX.length && KX[0].T > HY) return tag(ownTrip(l, due, true, A), "dep");
  const C = atM.length ? atM : KP,
    atE = (atM.length ? M : P) == Y, // the clocks are read at the end of the path
    out = (G, E, x) => {
      const w = laps || (X.g && D) ? before(l, G) : NO,
        L = G - X.up - w.w;
      if (L < due - 0.5) return null;
      let e = A && !KY.length ? after(l, E) : NO;
      if (rec && Y == P) {
        // the first ship to come here puts the station where it needs it; else it waits for it
        if (Y.o.th == null) Y.o.th = facing(l, Y, E) + Y.sd - Y.o.w * (E + Y.dn);
        e = { ...NO, w: until(place(l, Y, E) - facing(l, Y, E), Y.o.w) };
      }
      const r = flown(L, G, E, w, e, Y.dn, x + (X.o.no ? wayTilt(l, { G, E }) : 0));
      return { ...r, ...(atM.length && KP.length ? { aim: true } : {}), ...(bend ? { bend: corner(l, r) } : {}) };
    };
  if (!C.length) {
    const G = X.g && D ? a + part(facing(l, X, a) - place(l, X, a)) / (TAU / (4 * X.o.quarter) - TAU / m.T) : a;
    const r = out(G, G + c.tau, 0);
    if (!A || !Y.g || clockless(l, Y)) return r;
    // It may leave at any time and circles until its landing place comes round. A start from which no circling is left may land sooner.
    const d = Y.o.w - TAU / m.T,
      wait = d > 0 ? until(place(l, Y, G + c.tau) - facing(l, Y, G + c.tau), d) + 1 : 0,
      q = wait && out(G + wait, G + wait + c.tau, 0);
    return q && q.dock < r.dock - 1 ? q : r;
  }
  const { p, T } = outer(C),
    aims = !rec && X.o.no ? ((l.aims = l.aims || {})[[D, A]] = l.aims[[D, A]] || new Map()) : new Map(), // the same for every ship
    z0 = Math.ceil((a + (atE ? 0.7 * c.tau : 0) - p) / T - 1e-9);
  let r = null;
  for (let z = z0; z < z0 + 2000; z++) {
    const t = settle(C, p + z * T);
    let u = t + (atE ? -c.tau : c.tau),
      x = 0;
    const u0 = u;
    if (aims.has(z)) [u, x] = aims.get(z);
    else if (atM.length && KP.length) {
      const at = (q) => place(l, P, q),
        q = near(moon(t) + Math.PI - at(u), TAU) / P.o.w;
      if (Math.abs(q) > 0.3 * c.tau) x = Infinity;
      else [u, x] = best((q) => costOf(c, atE ? moon(t) - at(q) : at(q) - moon(t), Math.abs(t - q)), u + q, Math.min(0.1 * c.tau, 0.6 / Math.abs(P.o.w)));
      aims.set(z, [u, x]);
    }
    // a later launch may come down sooner: its landing place, or its station, is nearer then
    if (r && (atE ? t : u) >= r.dock - Y.dn - 1) break;
    const no = x == Infinity || (!any && (loops() ? Math.abs(u - u0) > 0.05 * c.tau : x > c.max)),
      f = no ? null : atE ? out(u, t, x) : out(t, u, x);
    if (f && (!r || f.dock < r.dock - 1)) r = f;
  }
  return r;
}
// Between two stations round one body: the ship leaves the real one and circles beside it, or beside the next one, until that is in place
function circles(l, due, D, A) {
  const { c } = l;
  let { x } = l;
  if (!D || (!A && c.pl.length > 1)) {
    const pl = x.pl.map((p, i) => ((i ? A : D) ? p : { ...p, la: [1, 0] }));
    x = { ...x, pl, lim: pl[D ? 0 : 1].la };
  }
  const r = sameGen(x, due - l.s0, l.e0 - l.s0);
  if (!r) return null;
  const L = r.L + l.s0,
    dock = r.dock + l.s0,
    G = L + r.n * r.Tp;
  return { ...r, L, dock, G, E: r.nb ? G + c.tau : dock };
}
// Between the ground and a station of the same body with the low orbit that was flown (G3a): up at once, then low circles until the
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
    return { L: due, G: a + w, E: a + w + c.tau, dock: a + w + c.tau, n: 0, Tp: p.T, nb: 0, x: 0, at: p.at, ok: true };
  }
  const E = a + c.tau,
    p = park(Y.b, Y.o.r, E, f0 + Math.PI),
    e = E + mod(l.ang(Y.o, E + Y.dn) - Y.sd - f0 - Math.PI, TAU) / (p.w - Y.o.w);
  return { L: due, G: a, E, dock: e + Y.dn, n: 0, Tp: 0, nb: 1, Tb: p.T, x: 0, at2: p.at, ok: true };
}
// ---- a trip between two planets, or two moons: a new path for each window
// An end without laps has to be in place at the very moment when the path leaves it or comes to it. It stands so once for every
// turn against the side of the ship, so it is one more clock beside those of the moons (clocks, in model.js), and the innermost one.
const clock = (l, s) => {
  const { c } = l,
    m = s.b == c.anc ? c.k1 || c.k2 : s.b,
    d = s.o.w - TAU / O[m].T;
  return Math.abs(d / s.o.w) < 1e-5 ? [] : [{ T: TAU / Math.abs(d), p: until(place(l, s, 0) - facing(l, s, 0), d), m, s }];
};
// the trip with the clocks of the ends that have no laps
function timed(l, D, A) {
  const k = +D + 2 * A,
    { c } = l;
  if (!l.timed) l.timed = [];
  if (!l.timed[k]) {
    const C1 = [...(D || clockless(l, l.X) ? [] : clock(l, l.X)), ...c.C1],
      C2 = [...(A || clockless(l, l.Y) ? [] : clock(l, l.Y)), ...c.C2],
      M = (C) => (C.length ? outer(C).T : 0);
    l.timed[k] = k == 3 ? c : { ...c, C1, C2, M1: M(C1), M2: M(C2), done: null, tries: null };
  }
  return l.timed[k];
}
// The trip of a start on the ground whose recorded way out is turned with it: the launch is free, but the corner that this leaves at the edge of
// the planet's space (cornerOut) may be at most OUTMOST. In a window where it is more, the launch moves some days, to the cheapest path
// with a corner that is small enough.
const OUTMOST = 90;
function turnedOut(l, c) {
  const M = c.C2.length ? outer(c.C2) : null,
    // the moment near e when the target is in place
    snap = (e) => (M ? settle(c.C2, e + near(M.p - e, M.T)) : e),
    cost = (g, e) => (e > g + 0.3 * c.tau && Math.abs(cornerOut(l, g, e)) <= OUTMOST ? trip(c, g, e) : Infinity),
    off = (g, e) => offTime(c, [0, e, g]);
  return {
    ...c,
    done: null,
    tries: null,
    move: ([x, e, g]) => {
      if (cost(g, e) < Infinity) return [x, e, g];
      // the ground stands right again after one turn against the planet's way round the Sun, so half of that is far enough
      const far = Math.PI / Math.abs(l.X.o.w - TAU / O[l.X.b].T),
        w = Math.max(far, 0.2 * c.tau);
      // the cheapest one of all, and the cheapest one that takes about as long as the recorded flight (G7)
      const search = (ok) => {
        let b = [Infinity, e, g];
        const at = (g, e) => {
          const z = snap(e),
            q = ok(g, z) ? cost(g, z) : Infinity;
          if (q < b[0]) b = [q, z, g];
        };
        for (let i = -30; i <= 30; i++) for (let k = -30; k <= 30; k++) at(g + (i * far) / 30, e + (k * w) / 30);
        for (let s = w / 30; s > 60; s /= 2) {
          const [, e, g] = b;
          for (let i = -2; i <= 2; i++) for (let k = -2; k <= 2; k++) at(g + (i * s) / 2, e + (k * s) / 2);
        }
        return b;
      };
      let b = search(() => true);
      if (off(b[2], b[1]) > NEAR) {
        const n = search((g, e) => off(g, e) <= NEAR);
        if (n[0] <= mayCost(c, b[0])) b = n;
      }
      return b[0] < Infinity ? b : null;
    },
  };
}
// Aiming at a place on the ground may cost AIM more than the path with both orbits. Above that the recorded way in, or out, is turned to its place.
// That leaves a corner at the edge of the planet's space: bend at a landing (above 90 degrees the icon jumps there), out at a start (90 at most, so
// the ship never jumps there). A landing on a moon that has to be in place itself is always turned. A station or a moon cannot
// be turned to another place, so it has no limit: the next window that works is taken.
function turnTrip(l, due, D, A) {
  const { X, Y } = l,
    far = (s) => s.g && !clockless(l, s),
    go = (d, a, out, bend) => {
      let c = timed(l, d || out, a || bend);
      if (out) c = (l.out = l.out || {})[!!(a || bend)] = l.out[!!(a || bend)] || turnedOut(l, c);
      const x = sides(l, d, a);
      return rare(c, due, x) || crossGen(c, due, x);
    },
    dep = !D && far(X),
    arr = !A && far(Y),
    ways = [[false, false], [true, false], [false, true], [true, true]].filter(([out, bend]) => (dep || !out) && (bend ? arr : !arr || !l.c.m2)),
    free = ways.length > 1 && go(D || X.g, A || Y.g),
    most = free ? free.x + AIM() : Infinity;
  // the last way has no limit: there is nothing after it
  for (const [i, [out, bend]] of ways.entries()) {
    const r = go(D, A, out, bend);
    if (r && (i == ways.length - 1 || r.x <= most)) return { ...r, ...(bend ? { bend: corner(l, r) } : {}), ...(out ? { out: cornerOut(l, r.G, r.E) } : {}) };
  }
  return null;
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
    l.v[0].c.tof = c.tof;
    // the same moons in place as on the whole trip
    l.v[0].c.C1 = c.C1;
    l.v[1].c.C2 = c.C2.slice(0, l.v[1].c.C2.length);
  }
  const [u, v] = l.v,
    A = on(l, "arr"),
    r = turnTrip(u, due, on(l, "dep"), true);
  if (!r) return null;
  // the low orbit in between is flown for any part of a lap
  const a = r.dock,
    p = park(v.X.b, v.X.o.r, a, 0);
  v.X.o.th = -p.w * a;
  const o = ownTrip(v, a, false, A) || ownTrip(v, a, false, loops() ? A : true, true);
  if (o) Object.assign(o, { L: a, Tp: p.T, at: p.at });
  return o && [{ ...r, l: u, due }, { ...o, l: v, due: a }];
}
// To a station round a planet, or to its ground, by a slingshot past one of its moons (l.past): the moon has to be in place
// on arrival, so this is a trip to that moon and one from it, without a stop. The ship comes in along a hyperbola that
// touches the moon's orbit where the moon is. How the moon bends the path is not worked out: the ship leaves it on the way down to the station.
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
    // outwards the planet catches up with the ship, so the ship comes in from the planet's front, inwards from behind it: this fixes
    // where the moon has to be
    outer(c.C2).p = mod(((c.r1 < c.r2 ? 1 : -1) * Math.PI) / 2 + nu - m.l0 + p.l0, TAU) / (TAU / m.T - TAU / p.T);
    // the way in from four times the moon's distance
    const a = m.a / (e - 1),
      F = Math.acosh((4 * m.a + a) / (a * e));
    // without circling the moon also has to be passed at the moment from which the way down ends at the station
    l.in = { e, a, F, t: (e * Math.sinh(F) - F) * Math.sqrt(a ** 3 / p.mu) };
    const t = { i, ang, kind: "cross", s0: l.s0, G0: l.G0, e0: l.e0, E0: l.E0 };
    l.v = [
      { ...t, X, Y: V, c, in: l.in },
      { ...t, X: V, Y, c: cross(V.b, V.h, Y.b, Y.o.h), from: m.n },
    ];
    l.v[0].c.tof = l.c.tof;
    const d = Y.o.w - TAU / m.T;
    // the ground of a planet that turns once in a lap of the moon (Duna and Ike) is in place whenever the moon is
    l.still = TAU / Math.abs(d) > YEARS();
    // else a way straight down gets no lap the flight did not have: the ship comes when the moon and the ground are in place together
    if ((loops() || Y.g) && !l.still) {
      c.C2.unshift({ T: TAU / Math.abs(d), p: until(l.ang(Y.o, l.v[1].c.tau + Y.dn) - Y.sd - m.l0 - Math.PI, d), m: m.n, s: Y });
      // The two are in place together only now and then, and then the whole way in is turned to them. How far (degrees), from the side the
      // ship comes from: the corner that this leaves at the edge of the planet's space, 90 at most where a path within G7 has it
      l.corner = (g, e) => 360 * near((m.l0 + (TAU * e) / m.T - nu - arcOf(c, g, e).in[1]) / TAU - 0.5, 1);
      c.side = ([, e, g]) => Math.abs(l.corner(g, e)) <= 90;
    }
  }
  const [u, v] = l.v,
    r = turnTrip(u, due, on(l, "dep"), true);
  if (!r) return null;
  const G = r.dock,
    E = G + v.c.tau,
    T = v.Y.o.T,
    w = ((m.l0 + (TAU * G) / m.T + Math.PI + v.Y.sd - l.ang(v.Y.o, E + v.Y.dn)) / TAU) * T,
    b = fit(T, v.c.lb[0], v.c.lb[1], l.still && Math.abs(near(w, T)) < 1e-3 * T ? 0 : w);
  return [
    { ...r, ...(l.corner ? { turned: l.corner(r.G, r.E) } : {}), l: u, due },
    { ...flown(G, G, E, NO, b, v.Y.dn, 0), l: v, due: G },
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
    const t = [...w.t];
    // without circling it leaves and arrives up to half a lap of the station earlier or later
    if (loops())
      for (const [s, i] of [[X, 0], [Y, t.length - 1]])
        if (!s.g) for (const k of clock(l, s)) t[i] += near(k.p - t[i], k.T);
    const a = before(l, t[0]),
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
  const { mu } = O[b],
    { r, burn } = lowest(mu, f[0], f[1], Math.abs(f[2]), 0.1 * O[b].R, O[b].soi),
    s = Math.sign(f[2]),
    // one half before the lowest point and one after it, which differ when the ship burned there
    [x, y] = [f[0], f[1]].map((v) => ({ a: mu / (v * v), e: 1 + (r * v * v) / mu })),
    [p, q] = [x, y].map((h) => s * Math.asin(1 / h.e)),
    far = Math.max(8 * r, ...by.filter((n) => O[n].par == b).map((n) => 2.4 * O[n].a)),
    w = i[1] + near(o[1] - i[1] - p - q, TAU) / 2 + p - (s * Math.PI) / 2;
  return { s, w, mu, far, x, y, r, burn, T: hyp(x, mu, far), To: hyp(y, mu, far) };
}
// seconds from the lowest point of a hyperbola to the distance r, and the place on it t seconds after that point
function hyp({ e, a }, mu, r) {
  const F = Math.acosh((r / a + 1) / e);
  return (e * Math.sinh(F) - F) * Math.sqrt(a ** 3 / mu);
}
// Solves e sinh F - F = n. The start lies beyond the answer, so that a way that only just escapes (e near 1) does not run off.
function alongHyp(e, n) {
  const m = Math.abs(n);
  let F = Math.min(Math.cbrt((6 * m) / e), Math.asinh(m / (e - 1)));
  for (let i = 0; i < 40; i++) F -= (e * Math.sinh(F) - F - m) / (e * Math.cosh(F) - 1);
  return Math.sign(n) * F;
}
function onPass({ s, w, mu, x, y, ...one }, t) {
  const { e, a } = x ? (t < 0 ? x : y) : one;
  const n = Math.sqrt(mu / a ** 3) * t;
  const F = alongHyp(e, n);
  const r = a * (e * Math.cosh(F) - 1),
    q = w + s * 2 * Math.atan(Math.sqrt((e + 1) / (e - 1)) * Math.tanh(F / 2));
  return [r * Math.cos(q), r * Math.sin(q)];
}
// where the ship is on that way in, s seconds before it passes the moon, seen from the planet; g: the moon's place then
function comesIn({ e, a, t }, s, g, M) {
  const n = Math.sqrt(M / a ** 3) * s;
  const F = alongHyp(e, n);
  const r = a * (e * Math.cosh(F) - 1),
    w = g - 2 * Math.atan(Math.sqrt((e + 1) / (e - 1)) * Math.tanh(F / 2));
  return [r * Math.cos(w), r * Math.sin(w)];
}
// A pair of bodies whose launch window comes less often than every 20 years: a ship that would wait more than 30 years for it takes the
// cheapest path of those 30. Stock: only Jool and Eeloo, 34 years.
const RARE = () => 20 * HY,
  YEARS = () => 30 * HY;
function rare(c, due, x) {
  if (!(c.P > RARE())) return null;
  const w = crossGen(c, due, x);
  if (w && w.G - due <= YEARS()) return null;
  // a try every half year or so, counted from the window, so that ships that wait together leave together
  const step = c.P / 80;
  let b = null;
  for (let k = Math.ceil((due + 10 * KD - c.W0) / step); c.W0 + k * step <= due + YEARS(); k++) {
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
    const all = [];
    for (let f = 0.35; f <= 2; f += 0.03) {
      let e = g + f * c.tau;
      if (c.M2) e = settle(c.C2, e + near(outer(c.C2).p - e, c.M2));
      all.push([trip(c, g, e), e, g]);
    }
    const [q, e] = nearFlown(c, all);
    b = { q, g, e };
    if (c.move) [b.q, b.e, b.g] = c.move([b.q, b.e, b.g]) || [b.q, b.e, b.g];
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
      L = S ? l.s0 + Math.ceil((due - l.s0) / S - 1e-9) * S : due;
    // the whole path turned to where the first place is when the second one is right
    r = { L, G: L + l.X.up, E: L + l.off - l.Y.dn, dock: L + l.off, n: 0, Tp: 0, nb: 0, x: 0, ok: true };
    // or with circles, when that docks first
    const o = (D || A) && circle !== false && (turns(l) ? round(l, due) : circles(l, due, D, A));
    if (o && (circle === undefined || o.dock < r.dock - 1)) r = o;
  } else if (own(l)) {
    r = ownTrip(l, due, D, A) || (loops() && ownTrip(l, due, D, A, true)) || tag(ownTrip(l, due, D, true), "arr");
  } else if (l.via) return byPlanet(l, due);
  else if (l.past) return bySling(l, due);
  else if (l.tour) return byTour(l, due);
  else if ((r = turnTrip(l, due, D, A))) r = { ...r, x: r.x + wayTilt(l, r) };
  return r && { ...r, l, due };
}
// how far the recorded way in is turned for a landing (degrees), measured from the side the ship comes from, which turns with
// the planet
const corner = (l, r) => 360 * near(((r.dock - l.e0) * l.Y.o.w) / TAU - (r.E - l.E0) / O[l.Y.b].T, 1);
// the same for a recorded way out that is turned with its launch, for a path from G to E: how far the ground has turned since the recorded
// launch, less how far the direction has in which the ship has to leave
const cornerOut = (l, G, E) => 360 * near(((G - l.G0) * l.X.o.w - arcOf(l.c, G, E).out[1] + arcOf(l.c, l.G0, l.E0).out[1]) / TAU, 1);
const tag = (r, need) => r && (need ? { ...r, need } : r);

// ---- one ship from start to end, not before `due`. Every trip takes the launch that arrives first. Then, from the last trip back to the
// first one, each leaves as late as it can for the next one to stay the same: nobody waits docked or on the ground for nothing.
// from: for a trip whose window is rare, not before when it may leave (sinceRare).
const stay = (s) => (loops() && !s.g ? s.o.T : s.stay || 0);
function runNew(R, due, from = []) {
  const t = [due],
    f = [];
  for (const l of R.legs) {
    t[l.i] = Math.max(t[l.i], from[l.i] || 0);
    const q = sailing(l, t[l.i]);
    if (!q) return null;
    f.push(q);
    t.push(q.dock + stay(l.Y));
  }
  for (let i = f.length - 1, by = f[i].dock; i >= 0; i--) {
    const l = R.legs[i];
    // the least fuel, then the fewest laps, then the latest start
    const [a, b] = [latest(l, t[i], by, true) || f[i], l.kind == "same" && !turns(l) && latest(l, t[i], by, false)],
      sum = (q, k) => q.o.reduce((n, z) => n + (z[k] || 0), 0),
      less = (k) => sum(b, k) - sum(a, k);
    f[i] = b && (less("x") || less("n") + less("nb") || a.L - b.L) < 0 ? b : a;
    by = f[i].L - stay(l.X);
  }
  return { ...pack(R, f.flatMap((q) => q.o), stay), from };
}
// one trip as a whole, also when it is flown in parts
function sailing(l, due, circle = true) {
  const r = fly(l, due, circle),
    o = r && [].concat(r);
  return o && { o, L: o[0].L, dock: o[o.length - 1].dock };
}
// The last flight of a trip that is there by `by`, or null when the first one from `from` on is not. A ship that may leave later never
// arrives sooner, so halving the time between the two finds it. circle: as in fly. The best path of 30 years (rare) is only kept until
// a real window is found: it never replaces another path.
function latest(l, from, by, circle) {
  let z = null,
    hi = by;
  for (let d = from; ; d = (from + hi) / 2) {
    const q = sailing(l, d, circle),
      best = !!q && q.o.some((r) => r.rare);
    if (q && !(best && z) && q.dock < by + 0.05) {
      z = q;
      from = Math.max(q.L, d);
    } else if (!z) return null;
    else hi = d;
    if (hi - from < 0.5) return z;
  }
}
function pack(R, o, stops = (s) => s.stay || 0) {
  return { o, L: o[0].L, end: o[o.length - 1].dock, ph: phases(o, stops) };
}
function phases(o, stops) {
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
        s = Math.min(r.L, d + stops(X));
      add("load", d, s, r);
      add("wait", s, r.L, r);
    }
    if (l.kind == "hop") return add("trip", r.L, r.dock, r);
    const a = r.L + X.up;
    add("up", r.L, a, r);
    // out: only today's game leaves before its window and waits far out from the planet
    add("circ", a, r.G - (r.farOut || 0), r);
    add("off", r.G - (r.farOut || 0), r.G, r);
    const t = l.in ? l.in.t : r.way ? r.way.T + r.E - r.way.at : r.near ? r.near.T : 0;
    add("trip", r.G + (r.after ? r.after.To : 0), r.E - t, r);
    add(r.near ? "past" : "in", r.E - t, r.E + (r.near ? r.near.To : 0), r);
    const e = r.dock - Y.dn;
    add("circ2", r.E, e, r);
    add("down", e, r.dock, r);
  });
  return p;
}
// ---- launch windows: a trip between two planets, or two moons, has one every c.P seconds, or as rarely as its moon comes by. Two bodies on
// one orbit have none: there it is as good at any time.
const windowed = (l) => l.kind == "cross" && l.c.turn && !l.c.still;
// The time between two windows for the ship r (s): that of the rarest pair, because the others are waited for there. A tour has the launches that
// check/tours.js found. 0 when the route has no windows.
const between = (R, r) =>
  Math.max(
    0,
    ...R.legs.filter(windowed).map((l) => {
      if (!l.tour) return Math.max(l.c.P, l.c.M1, l.c.M2);
      const g = r.o.find((z) => z.l.tour == l.tour).G,
        n = l.tour.L.find((w) => w.t[0] > g + 1);
      return n ? n.t[0] - g : 0;
    }),
  );
// One launch for each rare window: until half the time to the next one, 30 years at most, has gone by since the path that a ship took (at), a
// trip takes no other path. It would be the same window again, only worse. at(l): when that path began.
const sinceRare = (R, at) => R.legs.map((l) => (windowed(l) && !l.tour && l.c.P > RARE() ? at(l) + Math.min(l.c.P / 2, YEARS()) : 0));
const after1 = (R, r) => sinceRare(R, (l) => r.o.find((z) => z.l == l || (l.v && l.v.includes(z.l))).G);
// the ship after r for a route that launches at every window: the first one that is not there together with r. Ships that leave a
// little after r wait for the same window on the way.
function following(R, r) {
  const from = after1(R, r),
    go = (s) => runNew(R, r.L + s, from),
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
// At most this many ships of one flight are under way at the same time (G6): above that every second or third launch is used.
const MOST = 20;
function runsNew(R0, N = 12) {
  const R = R0.best || R0,
    far = R.legs.some((l) => windowed(l) && l.c.anc == "Sun"),
    ships = (next, n) => {
      const o = [];
      for (let r = runNew(R, R0.end0, sinceRare(R, (l) => l.G0)); r && o.length < n; r = next(r)) {
        // a ship that leaves later and is there sooner than the one before replaces it
        while (o.length && r.end < o[o.length - 1].end + 60) o.pop();
        o.push(r);
      }
      return o;
    },
    next = (r) => {
      // One ship at a time, for a route and for a loop. Only a trip from one planet to another has a ship for every window, when one flight
      // takes longer than the time between two.
      const w = between(R, r),
        q = far && r.end - r.L > w ? following(R, r) : null;
      // when a ship can leave at any time, the next one leaves when this one is done
      return q && (w || q.L - r.L > 120) ? q : runNew(R, r.end, after1(R, r));
    },
    a = ships(next, 4),
    gap = a.length > 1 ? (a[a.length - 1].L - a[0].L) / (a.length - 1) : Infinity,
    nth = Math.ceil((a.length && (a[0].end - a[0].L) / gap / MOST) - 1e-9),
    o = nth > 1 ? ships((r) => runNew(R, r.L + (nth - 0.5) * gap, after1(R, r)), N) : N > 4 ? ships(next, N) : a.slice(0, N);
  R0.over = o.some((r, i) => i && r.L < o[i - 1].end - 1);
  R0.nth = Math.max(1, nth);
  return o;
}
// how many ships the time between deliveries is averaged over: where good and bad launches come in long rows, more of them
const many = (R) => (R.legs.every((l) => l.kind != "cross") ? 200 : R.legs.some((l) => l.c && l.c.P > RARE()) ? 18 : 6);
// The table of every pair of bodies: the seconds between two deliveries from the low orbit of body a to that of b, or to a middle orbit when they
// are one body. runs: runsNew for the ideal rules, runsOld (today.js) for today's game. null: no launch fits.
function pairTime(a, b, runs) {
  const at = (n, h) => ({ b: n, h, stay: 10, lat: 0, lon: 0 }),
    R = build([at(a, O[a].lo), at(b, a == b ? O[b].mid : O[b].lo)], false),
    Q = R ? runs(R, many(R)) : [];
  return Q.length > 1 ? (Q[Q.length - 1].end - Q[0].end) / (Q.length - 1) : null;
}
// ---- why the ships leave as often as they do
// Everything that a trip waits for, in the order of the trip: T is how often it fits (s), by the places (stops of the route) and bodies
// (names) that then line up. One alone: it is back in its place on the way of its body.
// Q: the ships. An end that is turned to its ground (bend, out) has nothing to wait for.
function waitsFor(l, Q) {
  const { X, Y, c } = l,
    turned = (k) => Q.some((r) => r.o.some((z) => z.l == l && z[k] != null)),
    D = on(l, "dep") || turned("out"),
    A = on(l, "arr") || turned("bend"),
    of = (C) => C.map(({ T, m, s }) => ({ T, by: !s ? [m] : s.b == c.anc ? [s, m] : [s] }));
  if (l.kind == "hop") return [];
  if (l.kind == "same") {
    // by a low orbit from the ground it is only that orbit that has to fit, and nothing when the station stays over the launch site
    const low = X.g && D;
    if (low && TAU / Math.abs(X.o.w - Y.o.w) > 5 * HY) return [];
    return [{ T: TAU / Math.abs((low ? TAU / (4 * X.o.quarter) : X.o.w) - Y.o.w), by: low ? [Y] : [X, Y] }].filter((q) => q.T < 1e12);
  }
  if (own(l)) {
    const { atM, KP } = ownClocks(l, D, A);
    return of([...atM, ...KP]);
  }
  if (l.tour) return [{ T: 0, by: l.tour.q }];
  const k = l.past || l.via ? l.v && l.v[0].c : timed(l, D, A);
  return [{ T: c.P, by: [c.k1 || c.b1, c.k2 || c.b2] }, ...(k ? of([...k.C1, ...k.C2]) : [])];
}
// For a route R and its ships Q (runsNew): what sets the time between two launches, which is the rarest of all it waits for, and what comes of
// it. between: the places and bodies; also: what else has to be in place on that trip; beat: how often they line up; gap: how often a ship leaves; flight: how long one takes (all in
// seconds, on average); every: each how many-th time is used; longer: one flight takes longer than the beat; ships: under way at the same time at
// most; trip: which trip of the route it is; rare: a ship took the cheapest path of 30 years. When a ship can leave at any time between is
// empty and beat is 0. gap can be shorter than beat: circling, or an aimed path, makes more launches fit.
function reason(R, Q) {
  const mean = (f) => Q.reduce((a, r, i) => a + f(r, i), 0) / Q.length,
    n = Q.length - 1,
    gap = n > 0 ? (Q[n].L - Q[0].L) / n : 0,
    flight = mean((r) => r.end - r.L),
    all = (R.best || R).legs.flatMap((l) => waitsFor(l, Q).map((w) => ({ ...w, T: w.T || gap, trip: l.i }))),
    w = all.reduce((a, b) => (a && a.T >= b.T ? a : b), null);
  return {
    between: w ? w.by : [],
    also: w ? [...new Set(all.filter((q) => q.trip == w.trip).flatMap((q) => q.by))].filter((q) => !w.by.includes(q)) : [],
    beat: w ? w.T : 0,
    trip: w ? w.trip : -1,
    gap,
    flight,
    every: w ? Math.max(1, Math.round(gap / w.T)) : 1,
    longer: !!w && flight > w.T,
    rare: Q.some((r) => r.o.some((z) => z.rare)),
    ships: Math.max(...Q.map((q) => Q.filter((p) => p.L <= q.L && p.end > q.L).length)),
  };
}
