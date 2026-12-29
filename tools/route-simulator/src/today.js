// ---- Today's game: how the route scheduler on `main` times a route. This file is all of it: the launches (runsOld), the words
// about them (GAME, today) and the routes that are not worked out (notToday). A PR that changes the timing in the game changes
// this file, and what check/flown-lanes.js read from the flights. The ideal rules are in route.js, which reads nothing from here.
// ---- the launches, checked against real flights by check/flown-lanes.js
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
// to another planet: one launch per window. W: the launch that meets the window as recorded, L: the real one.
// turn: a ground start straight to the other planet, on a planet whose day is at most 100,000 s. It leaves at the hour nearest the
// window's best one at which the pad has turned as far as the path has, so it waits nowhere.
// slow: such a start on a planet with a longer day (Moho) leaves at the hour that suits it best, up to 0.3 of that day beside W, and
// waits nowhere. The hour is the game's own choice, so W stands for it here.
// Any other start, and a ground start that would skip more windows for that (it needs up to a day more), leaves on whole days; one that
// flies every second window or fewer keeps the true windows, leaves up to a day before W and waits far out from its planet, and so does
// that ground start (late). lands: a landing that has no room for its wait there flies fewer windows.
// Each window flies its own path (G7). On the round orbits of this page that is always the recorded one; on the real ones the ship leaves up to a
// fifth of the time between two windows before or after it and takes up to 20% longer or shorter. Here it only means that a ship on whole days leaves
// on the one nearest to its window. Without some days of room for that, and from a moon (moon), the
// spacing itself is rounded, and drifts.
// year: the launch planet's, target: the day of the planet it goes to, first: when the first launch may be.
function oldPlanet({ syn, span, due, first = due, day = 0, year = Infinity, turn, slow, target = 0, lands, moon }) {
  const spread = slow ? 0.6 * day : turn ? day : 0,
    kFree = Math.max(1, Math.ceil((span + spread + target) / syn - 1e-9));
  let k = Math.max(1, Math.ceil(span / syn - 1e-9)),
    exact = k > 1;
  const need = span + target + (exact ? day : 0);
  if (lands && need > k * syn) {
    const m = [2, 3, 4].find((m) => m > k && span + target + day <= m * syn);
    if (m) {
      k = m;
      exact = true;
    }
  }
  const free = slow || (turn && kFree <= k),
    late = turn && !free,
    hour = turn && free ? day / (1 - day / year) : 0;
  if (free) {
    day = 0;
    k = kFree;
    exact = true;
  }
  const whole = (t) => (day ? Math.round(t / day) * day : t),
    drifts = !exact && (moon || k * syn - need < 3 * day),
    P = drifts ? whole(syn) : k * syn,
    launch = (W) => {
      if (hour) return Math.round(W / hour) * hour;
      const a = day && (late || k > 1) ? mod(late ? W - (W / year) * day : W, day) : 0;
      return a && day - a >= 1 ? W - a : W;
    },
    j = Math.max(1, Math.ceil((first + 1.5 * day) / syn - 1e-9)) * syn;
  const W0 = k > 1 ? j : whole(j),
    at = (n) => (exact || drifts ? W0 + n * P : whole(j + n * P));
  let n = Math.max(0, Math.floor((due - W0) / P) - 1);
  while (launch(at(n)) < due - 1) n++;
  const trip = (W) => ({ L: launch(W), W: free ? launch(W) : W, exact, drifts, late, k, after: (n) => trip(W + n * syn) });
  return trip(at(n));
}
// The ships of a route to another planet that takes k windows (MissionLoopUnitBuilder.PlannedShips): one leaves at every window, or at
// every second or third where more than MOST would be under way. Each ship flies again after k windows.
function oldShips(k) {
  const every = Math.ceil(k / MOST - 1e-9);
  return { k, every, ships: Math.ceil(k / every - 1e-9) };
}
// a landing on a planet that turns once in more than 24 hours (Moho): its recorded way in is turned to its place, with no wait
const oldTurnsIn = ({ c, Y }) => c.anc == "Sun" && !c.m2 && Y.g && !locked(Y.b) && Y.o.T > 86400;
// a landing on any other planet: the path is aimed so that the ship arrives when the landing place has come round
const oldComesLater = ({ c, Y }) => c.anc == "Sun" && !c.m2 && Y.g && !locked(Y.b) && Y.o.T <= 86400;
// a landing on a moon of another planet that keeps one side to it, with no station on the way: the same, until that moon has
// come round
const oldMeetsMoon = ({ c, Y }, R) =>
  c.anc == "Sun" && !c.m1 && c.m2 == Y.b && Y.g && locked(Y.b) && R.P.every((p) => p.g);
// a flight that goes on from a station round another planet to one moon there, and touches no ground of the planet: the ship
// stays docked until the moon stands to the station as in the flight (`wait`: how often it does). The ground of a moon that
// turns by itself is not timed so, nor a station that gains less than a lap on the moon in each lap of the moon
const oldMoonPast = ({ c, Y }, R) => {
  const l = R.legs[R.cr + 1],
    m = l && l.Y.b;
  if (c.anc != "Sun" || c.m2 || Y.g || Y.b != c.k2 || !m || O[m].par != c.k2 || (l.Y.g && !locked(m)) || 2 * Y.o.T > O[m].T) return null;
  return R.P.every((p) => p.b == m || (p.b == c.k2 ? !p.g : !up(p.b).includes(c.k2)))
    ? { l, m, wait: 1 / (1 / Y.o.T - 1 / O[m].T), most: l.Y.g ? O[m].T : MOSTFORBOTH * O[m].T }
    : null;
};
// ... and docks with a station round that moon, which keeps its direction there: each pass of the moon's path is one chance. The
// ship leaves so much sooner or later than the pass as has that station in place too, as far as a burn on the coast makes up for it, and
// the path is turned by less than a quarter round, as for that station alone (oldStation). At most so many laps of the moon; where no
// pass in that time will do, the one that asks the least over the limits
const MOSTFORBOTH = 20;
const oldPastWait = ({ l, m, wait, most }, sh) => {
  const w0 = mod(-sh, wait),
    { X, Y } = l;
  let best = { w: w0 },
    least = Infinity;
  for (let w = w0; m && !Y.g && w < most; w += wait) {
    const x = -near(sh + w, Y.o.T);
    if (w + x <= 0) continue;
    const off = Math.abs(near(sh + w + x, O[m].T)) / (O[m].T / 4),
      over = Math.max(off, oldOver(l, 0, x * (X.o.w - TAU / O[m].T)));
    if (over < least) [best, least] = [{ w: w + x, both: true }, over];
    if (over <= 1) break;
  }
  return best;
};
// a flight that goes on from a station round another planet to a second one there, and to no ground or moon of that planet: the
// ship stays docked until the second one stands to the first as in the flight. Not two on one orbit, which never come nearer,
// nor a flight that comes back to the first
const oldStationPast = ({ c, Y }, R) => {
  const l = R.legs[R.cr + 1];
  if (c.anc != "Sun" || c.m2 || Y.g || Y.b != c.k2 || !l || l.Y.b != c.k2) return null;
  if (R.P.some((p) => up(p.b).includes(c.k2) && (p.g || p.b != c.k2)) || R.legs.some((z, i) => i > R.cr && z.Y.o == Y.o)) return null;
  const wait = 1 / Math.abs(1 / Y.o.T - 1 / l.Y.o.T);
  return isFinite(wait) ? { l, wait, most: wait } : null;
};
const oldPast = (F, R) => oldMoonPast(F, R) || oldStationPast(F, R);
// a dock with a station round another planet: the same, until that station has come round, for a flight that goes to no moon
// there, or waits docked for it
const oldMeetsStation = ({ c, Y }, R) =>
  c.anc == "Sun" && !c.m2 && !Y.g && Y.b == c.k2 && (oldMoonPast({ c, Y }, R) || R.P.every((p) => p.b == c.k2 || !up(p.b).includes(c.k2)));
// ... and that also lands on that planet: the station and the landing place are in place together, about once per lap
const oldLandsToo = (F, R) => oldMeetsStation(F, R) && R.P.some((p) => p.g && p.b == F.c.k2);
// a start at a station round the planet it leaves: it undocks less than a lap from the window, when the station stands to the
// turned path as in the flight
const oldLeavesStation = (R) => {
  const l0 = R.legs[0];
  return R.cr == 0 && !l0.X.g && l0.c.anc == "Sun" && l0.X.b == l0.c.k1;
};
// a flight that goes up to a station round the planet it leaves first: it undocks as one that starts there, and lifts off on the
// last pass of the station over the launch site before that, so it waits docked for the rest
const oldClimbs = (R) => {
  const F = R.legs[1],
    X = R.P[0];
  return R.cr == 1 && X.g && F.c.anc == "Sun" && X.b == F.c.k1 && F.X.b == X.b && !F.X.g;
};
// a dock at a station round one moon of another planet, with no ground of that moon and nothing else there on the way: each
// launch takes a turn of its path that has the moon and the station in place
const oldMeetsMoonStation = ({ c, Y }, R) =>
  c.anc == "Sun" && c.m2 == Y.b && !Y.g && c.C2.length == 1 && 2 * Y.o.T <= O[Y.b].T &&
  R.P.every((p) => !up(p.b).includes(c.k2) || (!p.g && p.b == Y.b));
// The wait for it: the shortest that has the station in place, where the path is turned by less than a quarter round. The turn
// is the share of the moon's lap by which the moon is not where it was.
const oldStation = (shift, T, Tm) => {
  let h = mod(-shift, T);
  while (Math.abs(near(shift + h, Tm)) > Tm / 4) h += T;
  return h;
};
// what oldPlanet needs to know of a route whose first trip to another body goes to another planet
function planetTrip(R) {
  const l0 = R.legs[0],
    F = R.legs[R.cr],
    { k1, k2, syn } = F.c,
    first = R.end0 - l0.s0,
    A = oldLeavesStation(R) || oldClimbs(R),
    past = oldPast(F, R),
    day = k1 && !A ? rot(k1) : 0;
  return {
    syn,
    span: first,
    first,
    day,
    year: k1 ? O[k1].T : Infinity,
    moon: !!F.c.m1,
    turn: A || (F === l0 && l0.X.g && l0.X.b == k1 && day <= 1e5),
    slow: F === l0 && l0.X.g && l0.X.b == k1 && day > 1e5,
    // no wait there, no room for one
    target: oldMeetsStation(F, R) && !oldLandsToo(F, R) ? F.Y.o.T + (past ? past.most : 0) : k2 && !oldTurnsIn(F) ? rot(k2) : 0,
    lands: !!k2 && !oldTurnsIn(F) && !locked(k2) && R.P.every((p) => !up(p.b).includes(k2) || (p.g && p.b == k2)),
  };
}
// a moon of a moon: the inner one exactly in place, then whole laps of it until the outer one is within half a lap of it
const oldMoons = (shift, C2) => {
  const T = O[C2[0].m].T,
    To = C2[1] && O[C2[1].m].T,
    h = mod(-shift, T);
  for (let n = 0; To && n < 64; n++) if (Math.abs(near(shift + h + n * T, To)) <= T / 2) return h + n * T;
  return h;
};
const oldHold = (shift, T, Tb) => mod(-shift + (Tb ? (T * shift) / Tb : 0), T);
// Between two stations round one body today's game circles as the ideal view does, and circles again on the leg to a
// third station. At every station after that it waits docked for whole laps until the next one is in place (oldLaps).
// Where the path turned with the station the ship leaves gets there sooner and keeps it docked no longer, it flies that (oldTurnedOn).
// `up`: the shift of a turned launch from the ground (oldTurned), whose first trip is flown as recorded.
function oldCircling(R, d, up = 0) {
  const o = [];
  R.legs.forEach((l, i) => {
    const on = i ? i < 2 && oldNext(R) : !up;
    const pd = i ? o[i - 1].dock : d,
      turn = (up * R.P[0].o.w) / l.Y.o.w,
      sh = i ? pd - R.legs[i - 1].e0 + (i > 1 && oldNext(R) ? oldLaps(l, pd - R.legs[i - 1].e0 - turn) : 0) : up;
    let r = on ? fly(l, i ? pd + (l.X.stay || 0) : pd) : null;
    const t = r && i && !up && oldTurnedOn(l, pd, r);
    if (t) {
      o.push(t);
      return;
    }
    if (!r) {
      const climb = l.kind == "hop" ? 0 : l.X.up,
        dn = l.kind == "hop" ? 0 : l.Y.dn,
        // the flown laps of a turned flight stay in it
        w = (up && l.w) || 0,
        Tp = per(O[l.X.b].mu, O[l.X.b].R + O[l.X.b].lo * 1e3);
      r = { l, due: 0, x: 0, n: Math.round(w / Tp), Tp, nb: 0, L: l.s0 + sh, G: l.s0 + sh + climb + w, dock: l.e0 + sh };
      r.E = l.kind == "cross" ? l.E0 + sh : r.dock - dn;
    }
    // a turned flight comes to its recorded place over the ground, where a station is again after a pass
    const T = l.Y.o.T,
      e = l.Y.g && up ? near(r.dock - l.e0 - up, T) : near(r.dock - l.e0 - turn, T);
    r.off = (Math.abs(e) / T) * 360;
    r.miss = up && on
      ? 0
      : lost(l, null, sh)
      ? 1e9
      : l.kind != "hop" && r.off > (l.Y.g ? 5.01 : 3.01)
        ? ((Math.abs(e) * TAU) / T) * (l.Y.g ? O[l.Y.b].R * Math.cos(l.Y.lat * RAD) : l.Y.o.r)
        : 0;
    o.push(r);
  });
  return o;
}
// Trip l on a path turned with the station the ship docked at `pd`, from the first time after a stop of 10 seconds that the next one stands to it
// as recorded. Nothing when `r`, circling, docks as soon or leaves the station sooner.
function oldTurnedOn(l, pd, r) {
  if (l.kind != "same" || l.X.g || l.Y.g) return null;
  const q = Math.abs(1 / l.X.o.T - 1 / l.Y.o.T);
  if (q * l.X.o.T < 1e-7) return null;
  const sh = Math.ceil((pd + 10 - l.s0) * q - 1e-9) / q;
  if (l.e0 + sh > r.dock - 1 || l.s0 + sh > r.L + 1e-6) return null;
  return { l, due: 0, x: 0, n: 0, Tp: r.Tp, nb: 0, L: l.s0 + sh, G: l.s0 + sh + l.X.up, dock: l.e0 + sh, E: l.e0 + sh - l.Y.dn, off: 0, miss: 0 };
}
// The time in whole laps docked at the station of trip l that bring the next one within a 120th of its lap of its recorded
// place, `late` seconds behind it without them. 0 when 1,024 laps do not: the trip is then flown as recorded.
function oldLaps(l, late) {
  for (let n = 0; n <= 1024; n++) if (Math.abs(near(late + n * l.X.o.T, l.Y.o.T)) <= l.Y.o.T / 120) return n * l.X.o.T;
  return 0;
}
// Are the trips after the first one timed: from the first station (after the one it starts at, or the ground) on to another, and
// so on, also back to one the route was at. Not when it lands later: it is then flown as recorded.
const oldNext = (R) =>
  R.cr < 0 && R.legs.length > 1 && R.legs[1].kind == "same" && !R.legs[1].X.g && !R.P.some((p, i) => i > 1 && p.g);
// From the ground to a station, for a route that never leaves its planet, or to the ground of a moon over the equator:
// the whole recorded flight is turned with the planet and leaves whenever the station or the moon is in place. A stop on the
// ground on the way is cut short, and such a route keeps its windows.
function oldTurned(R) {
  const P = R.P;
  return R.cr < 0 ? stationPass(P) : moonPass(R);
}
function moonPass(R) {
  const P = R.P;
  // from the ground of one moon to the ground of another one of the same planet: whenever the two stand as recorded
  if (P.length == 2 && P.every((p) => p.g && locked(p.b)) && P[0].b != P[1].b && O[P[0].b].par == O[P[1].b].par && O[O[P[0].b].par].par) {
    // two moons on one orbit always do: any time is a launch time
    const T = O[P[0].b].T,
      q = Math.abs(1 / T - 1 / O[P[1].b].T);
    return q * T <= 1e-5 ? T / 360 : 1 / q;
  }
  const c = R.cr ? null : R.legs[0].c,
    m = c && c.anc == P[0].b ? c.k2 : c && c.anc == P[1].b ? c.k1 : null;
  if (!m || c.k1 == c.k2 || P.some((p) => !p.g) || new Set(P.slice(1).map((p) => p.b)).size > 1) return 0;
  // a moon that wanders off the turned path is met with a burn on the way, so it fits at every line-up. One that stays over the
  // same ground is always there: any time is a launch time (steps of a 360th of its lap). One that nearly does lines up too seldom
  const day = rot(O[m].par),
    q = Math.abs(1 / day - 1 / O[m].T);
  if (!locked(m)) return 0;
  return q * day <= 1e-5 ? O[m].T / 360 : q < 90 / 1e9 ? 0 : 1 / q;
}
function stationPass(P) {
  const A = P[0].o,
    st = P.filter((p) => !p.g).map((p) => p.o);
  if (
    !P[0].g ||
    !st.length ||
    P.some((p, i) => p.b != P[0].b || (i && i < P.length - 1 && p.g))
  )
    return 0;
  const q = Math.abs(A.w - st[0].w) / TAU;
  return q * A.T < 1e-7 ? 0 : 1 / q;
}
// From the ground to one station round the same body, and down again or not, flown by a low orbit: when the station passes over the
// launch site less often than every second lap of that orbit, the ship circles there until the station is in place (LowOrbitLaunch.cs).
const oldLowOrbit = (R) => {
  const l = R.legs[0],
    pass = stationPass(R.P) || Infinity;
  return (
    R.P[0].g && !R.P[1].g && R.legs.length < 3 && R.P.every((p) => p.b == R.P[0].b) && (R.legs.length < 2 || R.P[2].g) &&
    l.kind == "same" && on(l, "dep") && pass > 2 * per(O[l.X.b].mu, O[l.X.b].R + O[l.X.b].lo * 1e3)
  );
};
// From a station down to the ground of the same body, on to more ground there or not, and up to the same station again or to none: the time between
// two passes of that station over the recorded ground, 0 for any other route. The whole flight is flown over that ground, so one pass has
// everything in place (MissionLoopUnitBuilder.StationToGround.cs, SameStationLaunch.cs). A station that hardly moves over the ground (passes more than
// 20 years apart) is not timed so.
const oldDown = ({ P }) => {
  const [X, Y] = P,
    pass = P.length > 1 && !X.g && Y.g && P.every((p) => p.b == X.b && (p.g || p.o == X.o)) ? TAU / Math.abs(X.o.w - Y.o.w) : 0;
  return pass < 20 * KY ? pass : 0;
};
// From one station down to the ground of the same body and up to another one, and down again or not: the time between two passes of the first
// station over the recorded ground (MissionLoopUnitBuilder.GroundBetweenStations.cs), 0 for any other route. A third station
// is not timed, the first one again is oldDown.
const oldByGround = ({ P }) =>
  (P.length == 3 || (P.length == 4 && P[3].g)) && !P[0].g && P[1].g && !P[2].g && P[2].o != P[0].o && P.every((p) => p.b == P[0].b)
    ? TAU / Math.abs(P[0].o.w - P[1].o.w)
    : 0;
// Such a ship leaves on a pass, so it lands on its place as recorded. After the climb it circles in the low orbit that was flown (LowOrbitLaunch.cs),
// or without one stands on the ground (GroundWaitLaunch.cs), until the second station is in place. When it would get there as soon from the
// next pass, it waits docked at the first station for that one.
function oldFromStation(R, d, pass) {
  const from = (due) => {
    const o = [fly(R.legs[0], due, false)];
    for (const l of R.legs.slice(1)) o.push(o[l.i - 1] && fly(l, o[l.i - 1].dock + (l.X.stay || 0)));
    return o;
  };
  let o = from(d);
  for (let z = 0; z < 4096 && o.every(Boolean) && o[1].G - o[1].l.X.up - o[1].due >= pass; z++) {
    const next = from(o[0].L + pass / 2);
    if (!next.every(Boolean) || next[1].dock > o[1].dock + 1) break;
    o = next;
  }
  return o;
}
// Between a planet and one of its own moons with a station at either end, out, home or both (MoonMeeting.cs): the two trips and the times at which the
// moon's end is in place, {out, home, T}; null for any other route. One stop at the moon, and at most one at the planet before and after it, or two where
// the first is the ground and the second a station (up, up to the station), or the other way round after it (down): those stand together once per pass.
// At the moon the station may come after its ground (off) or before it (onward): a ground that turns against its moon is waited for in the low orbit
// there, on the way down also in the station's orbit when no other was flown (LowOrbitWait.TryFindOverGround). Without a station such a ground is not timed. The low orbit after a dock with the first station, which the game waits in too, is no stop of this
// page: such a trip is flown as one without.
const flownLow = (l) => on(l, "dep"); // `on` is a trip in here
function oldMeeting({ P, legs }) {
  const by = legs.find((l) => own(l) && !deep(l)),
    m = by && (by.c.k1 ? by.X : by.Y),
    k = P.indexOf(m),
    X = P[0],
    Z = P[P.length - 1],
    // on to the ground of the moon from its station, or up to that from the ground
    on = P.length == k + 2 && m && !m.g && Z.g && Z.b == m.b ? legs[k] : null,
    off = k == 1 && !m.g && X.g && X.b == m.b ? legs[0] : null,
    trip = (l) => l && l.kind == "same" && l.X.g != l.Y.g,
    up = k == 2 && X.g && trip(legs[0]) ? legs[0] : null,
    down = P.length == k + 3 && Z.g && trip(legs[k + 1]) ? legs[k + 1] : null;
  if (!m || k > (up ? 2 : 1) || P.length > k + (down ? 3 : 2) || P.every((p) => p.g) || P.some((p) => p != m && p.b != O[m.b].par && !(on && p == Z) && !(off && p == X)) || (m.g && !locked(m.b)) || (off && !locked(m.b) && !flownLow(off))) return null;
  const out = k && !off ? legs[k - 1] : null,
    home = on ? null : legs[k] || null,
    // the end that sets the launches: the station at the moon, else the one at the planet, where the other end has a low orbit or nothing to wait for
    s = !m.g ? m : home && !home.Y.g ? home.Y : out.X,
    q = Math.abs(s.o.w / TAU - 1 / O[m.b].T);
  return q * O[m.b].T < 1e-3 || [up, down].some((l) => l && !passOf(l)) ? null : { up, down, on, off, out, home, T: 1 / q };
}
// How often the station of a trip between it and the ground stands over that ground as recorded.
const passOf = (l) => stationPass(l.X.g ? [l.X, l.Y] : [l.Y, l.X]);
// A trip flown as recorded, sh later.
const asFlown = (l, sh) => ({
  ...flown(l.s0 + sh, l.s0 + sh + (l.X.up || 0) + (l.w || 0), l.e0 + sh - l.Y.dn, { w: l.w || 0, n: Math.round((l.w || 0) / l.X.o.T), Tp: l.X.o.T }, NO, l.Y.dn, 0),
  l,
  due: l.s0 + sh,
});
// The coast is flown up to 5% longer or shorter for the place at the planet, and its end there is bent aside, by BEND at most (MoonWay.cs).
const OLDCOAST = 0.05,
  BEND = 0.35;
// The burn for a coast that is x seconds longer and bent by `bent`, at its end near the planet (MoonBends.cs); null when it is more than the game allows.
const oldAim = (l, x, bent) => oldAimed(l, x, bent).dv;
// How many times its limit such a coast is at most, in length, bend or burn
const oldOver = (l, x, bent) => oldAimed(l, x, bent).over;
function oldAimed(l, x, bent) {
  const { c } = l,
    k = c.k1 ? 1 : 0,
    m = O[c.k1 || c.k2],
    end = (th, dt) => {
      const [u, v] = lamb(c.mu, c.r1, c.r2, th, dt)[k],
        [C, S] = k ? [Math.cos(th), Math.sin(th)] : [1, 0];
      return [u * C + v * S, v * C - u * S];
    },
    p = end(Math.PI, c.tau),
    q = end(Math.PI + (k ? bent : -bent), c.tau + x),
    dv = Math.hypot(q[0] - p[0], q[1] - p[1]),
    most = 100 + 1.5 * Math.sin(m.plane.inc) * ((TAU * m.a) / m.T),
    over = Math.max(Math.abs(x) / (OLDCOAST * c.tau), Math.abs(bent) / BEND, dv / most);
  return { dv: over <= 1 ? dv : null, over };
}
// The way out from a station: its ship first goes on round in the station's orbit, by as much as the moon has gone round, and what the station is behind
// then is made up on the coast. {w, x}: those two times; null when the coast cannot.
function oldLeaves(l, shift) {
  const { o } = l.X,
    turn = mod((TAU / O[l.c.k2].T) * shift, TAU),
    x = near(o.w * shift - turn, TAU) / o.w;
  return oldAim(l, x, 0) == null ? null : { w: { w: turn / o.w, n: 0, Tp: o.T, at: (t) => l.ang(o, t) }, x };
}
// A trip with no low orbit at the planet: how much longer the coast is for a path that ends at the recorded place there, on the turning ground or in
// front of the station (MoonWay.TryFlyToThePath on the way home). sg: 1 on the way home, -1 on the way out. null when no burn the game allows brings it there.
function oldCoast(l, s, shift, sg) {
  const m = TAU / O[l.c.k1 || l.c.k2].T,
    turn = m * shift,
    // on the way home the path is turned with the moon up to the station too: every pass of the station there that the coast can take
    path = !s.g && sg > 0,
    r = s.o.w - m,
    first = path && Math.ceil((-OLDCOAST * l.c.tau + shift) * (r / TAU)),
    X = s.g
      ? Array.from({ length: 33 }, (_, i) => ((i - 16) / 16) * OLDCOAST * l.c.tau)
      : path
        ? Array.from({ length: Math.ceil((2 * OLDCOAST * l.c.tau * r) / TAU) }, (_, i) => ((first + i) * TAU) / r - shift)
        : [(-sg * near(s.o.w * shift, TAU)) / s.o.w];
  let best = null,
    least = Infinity;
  for (const x of X) {
    const dv = oldAim(l, x, path ? m * x : near((s.g ? s.o.w * (shift + sg * x) : 0) - turn, TAU));
    if (dv != null && dv < least) [best, least] = [x, dv];
  }
  return best;
}
// The next such flight from `due` on: the whole of it is turned with the moon, and stays there as long as it was recorded. On both ways the place at the
// planet is waited for in the low orbit that was flown (before, after), or on the coast.
function oldThere(R, { up, down, on: onward, off, out, home, T }, due) {
  for (let n = Math.ceil((due - R.legs[0].s0) / T - 1e-9), z = 0; z < 4096; z++, n++) {
    const sh = n * T,
      o = [];
    if (out) {
      const G = out.G0 + sh,
        low = out.X.g && on(out, "dep"),
        by = low ? { w: before(out, G), x: 0 } : out.X.g ? { w: NO, x: oldCoast(out, out.X, sh, -1) } : oldLeaves(out, sh);
      if (!by || by.x == null) continue;
      let { w, x } = by;
      if (up) {
        // the last pass of the first station that leaves time for it: the ship circles there for the rest
        const pass = passOf(up),
          first = Math.floor((sh - x) / pass + 1e-9) * pass,
          S = out.X.o,
          extra = out.G0 - out.s0 + sh - x - first;
        if (up.s0 + first < due - 0.5) continue;
        w = { w: extra, n: Math.floor(extra / S.T), Tp: S.T, at: (t) => out.ang(S, t) };
        o.push(asFlown(up, first));
      }
      if (G - x - out.X.up - w.w < due - 0.5) continue;
      o.push({ ...flown(G - x - out.X.up - w.w, G - x, out.E0 + sh, w, NO, out.Y.dn, 0), l: out, due });
    }
    if (off) {
      const z = locked(off.X.b) ? asFlown(off, sh) : latest(off, off.s0 + sh - 4 * off.Y.o.T, off.e0 + sh, true);
      if (!z || z.dock < off.e0 + sh - 1 || z.L < due - 0.5) continue;
      o.push(...(z.o || [z]));
    }
    // a moon that keeps one side to its planet takes its ground along
    if (onward) o.push(locked(onward.Y.b) ? asFlown(onward, sh) : fly(onward, onward.s0 + sh));
    if (home) {
      const E = home.E0 + sh,
        low = home.Y.g && on(home, "arr"),
        x = low ? 0 : oldCoast(home, home.Y, sh, 1);
      if (x == null) continue;
      let w = low ? after(home, E) : NO,
        last = 0;
      if (down) {
        // the next pass of the station over the ground below it
        const pass = passOf(down),
          S = home.Y.o;
        last = Math.ceil((sh + x) / pass - 1e-9) * pass;
        w = { w: last - sh - x, n: Math.floor((last - sh - x) / S.T), Tp: S.T, at: (t) => home.ang(S, t) };
      }
      o.push({ ...flown(home.s0 + sh, home.G0 + sh, E + x, NO, w, home.Y.dn, 0), l: home, due: home.s0 + sh });
      if (down) o.push(asFlown(down, last));
    }
    return o;
  }
  return null;
}
// From the ground of a moon to a station round its planet and back to that moon (MoonRoundTrip.cs): the two trips, null for any other route.
const oldRound = ({ P, legs }) =>
  P.length == 3 && P[0].g && P[2].g && !P[1].g && P[0].b == P[2].b && O[P[0].b].par == P[1].b && legs.every((l) => own(l) && !deep(l)) ? legs : null;
// The edge of a moon's space is passed at an angle when the ground there turned by itself and was not waited for: one of the speed it is passed with by
// 0.75 of it is the most (MoonBend.Limits), so this is the largest turn.
const OLDEDGE = 2 * Math.asin(0.75 / 2);
// The next such flight from `due` on: the station is in place once a lap, and each way is turned to where the moon is when the ship leaves it, or comes
// back. The rest is waited beside the station when the moon goes round level, else the coast is longer or shorter. A moon's ground that turns by
// itself is waited for in the low orbit there, or turns with the part of the flight at the moon.
function oldRoundTrip(R, [out, back], due) {
  const S = R.P[1].o,
    m = R.P[0].b,
    wm = TAU / O[m].T,
    level = Math.abs(O[m].plane.inc) < 0.02,
    // one way of a flight that docks `sh` later: {at: how much later it is at the moon, x: how much longer its coast is, w: what it waits beside the station}
    way = (l, sh, sg) => {
      const ground = (at) => (locked(m) || on(l, sg > 0 ? "dep" : "arr") ? 0 : near((TAU / rot(m) - wm) * at, TAU));
      if (level) {
        let w = 0;
        for (let i = 0; i < 20; i++) w = (sg > 0 ? mod(-wm * (sh - w), TAU) : mod(wm * (sh + w), TAU)) / S.w;
        return { at: sh - sg * w, x: 0, w };
      }
      let best = null,
        least = Infinity;
      for (let i = -16; i <= 16; i++) {
        const x = (i / 16) * OLDCOAST * l.c.tau,
          at = sh - sg * x,
          dv = Math.abs(ground(at)) > OLDEDGE ? null : oldAim(l, x, near(-wm * at, TAU));
        if (dv != null && dv < least) [best, least] = [{ at, x, w: 0 }, dv];
      }
      return best;
    };
  for (let n = Math.ceil((due - R.legs[0].s0) / S.T - 1e-9), z = 0; z < 4096; z++, n++) {
    const sh = n * S.T,
      a = way(out, sh, 1),
      b = a && way(back, sh, -1);
    if (!b) continue;
    const G = out.G0 + a.at,
      E = back.E0 + b.at,
      up = locked(m) || !on(out, "dep") ? NO : before(out, G),
      down = locked(m) || !on(back, "arr") ? NO : after(back, E),
      round = (w, l) => (w ? { w, n: Math.floor(w / S.T), Tp: S.T, at: (t) => l.ang(S, t) } : NO);
    if (G - out.X.up - up.w < due - 0.5) continue;
    return [
      { ...flown(G - out.X.up - up.w, G, out.E0 + sh - a.w, up, round(a.w, out), out.Y.dn, 0), l: out, due },
      { ...flown(back.s0 + sh, back.G0 + sh + b.w, E, round(b.w, back), down, back.Y.dn, 0), l: back, due: back.s0 + sh },
    ];
  }
  return null;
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
  const pass = oldTurned(R) || oldDown(R),
    // a run to a station waits there for the next one; a run to a moon is flown as recorded
    circled = circles || (pass && R.cr < 0),
    sun = F && F.c.turn && F.c.anc == "Sun" ? planetTrip(R) : null;
  const low = oldLowOrbit(R),
    ground = oldByGround(R),
    meeting = oldMeeting(R),
    round = oldRound(R);
  // to another planet: the first launch, and the ships that follow it (R.fleet, for the words on the page)
  let fleet = null,
    first = null;
  for (let i = 0; i < N; i++) {
    const there = meeting ? oldThere(R, meeting, d) : round && oldRoundTrip(R, round, d);
    if (there) {
      const r = pack(R, there);
      r.old = true;
      o.push(r);
      d = r.end;
      continue;
    }
    if (low || ground) {
      const o1 = ground ? oldFromStation(R, d, ground) : [];
      if (low) for (const [j, l] of R.legs.entries()) o1.push(fly(l, j ? o1[j - 1].dock + (l.X.stay || 0) : d));
      if (o1.every(Boolean)) {
        const r = pack(R, o1);
        r.old = true;
        o.push(r);
        d = r.end;
        continue;
      }
    }
    if (pass && !circled) {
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
            E: l.kind == "cross" ? l.E0 + sh : l.e0 + sh - (l.kind == "hop" ? 0 : l.Y.dn),
          })),
        );
      r.old = true;
      o.push(r);
      d = r.end;
      continue;
    }
    if (circled) {
      const r = pack(R, oldCircling(R, d, pass && Math.ceil((d - l0.s0) / pass - 1e-9) * pass));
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
      hl = 0,
      out = 0,
      undock = null;
    const due = d - l0.s0;
    if (F) {
      const c = F.c,
        Y = F.Y;
      at = parked;
      if (sun) {
        if (!i) {
          first = oldPlanet({ ...sun, due });
          fleet = oldShips(first.k);
        }
        let { L: at, W } = fleet.ships > 1 ? first.after(Math.floor(i / fleet.ships) * fleet.k + (i % fleet.ships) * fleet.every) : oldPlanet({ ...sun, due });
        // the station it leaves goes round to where the turned path starts; the trip still meets the window
        const T = F.X.o.T,
          a = oldLeavesStation(R) || oldClimbs(R) ? near(W / sun.year - W / T, 1) * T : 0;
        L = a ? (fleet.ships < 2 && W + a < due - 1 ? W + a + T : W + a) : at;
        if (oldClimbs(R)) {
          const pass = 1 / Math.abs(1 / T - 1 / X.o.T);
          undock = L;
          L = Math.floor((undock + F.s0 - l0.e0 - (l0.Y.stay || 0)) / pass + 1e-9) * pass;
        }
        out = a ? 0 : W - L;
        // aimed at the planet, then a wait at its edge: for its moon, else for the place on or round it
        hold = oldMeetsMoonStation(F, R) ? oldStation(W, Y.o.T, O[c.m2].T) : c.m2 ? oldMoons(W, c.C2) : c.k2 && !(Y.g && locked(Y.b)) && !oldTurnsIn(F) ? oldHold(W, oldLandsToo(F, R) ? 1 / Math.abs(1 / Y.o.T - 1 / rot(c.k2)) : Y.o.T, Y.g && O[c.k2].T) : 0;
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
    const past = F && oldPast(F, R);
    let both = false;
    const q = R.legs.map((l) => {
      const r = { l, x: 0, n: 0, nb: 0, due: 0 };
      if (past && l === past.l) {
        const wait = oldPastWait(past, sh);
        sh += wait.w;
        both = wait.both;
      }
      if (l === F && undock != null) sh = undock;
      r.L = l.s0 + sh;
      r.G = r.L + (l.kind == "hop" ? 0 : l.X.up);
      if (l.w) {
        r.G += l.w + ex;
        r.n = Math.round((l.w + ex) / lap);
        r.Tp = lap;
        sh += ex;
      } else if (l === at) lab(r, ex, X.g ? lap : l.c.Tt);
      if (l === cl) lab(r, co, l.c.Tt);
      if (l === F && out > 1) {
        r.farOut = out;
        r.G += out;
        sh += out;
      }
      // down to the launch body after changed laps: round its last orbit until its place is under it again, less than a lap
      const down = X.g && tl && l !== tl && l.kind == "same" && !l.X.g && l.Y.g && l.Y.b == X.b && !!ex;
      if (down) lab(r, mod(ex / X.o.T, 1) / (1 / l.c.Tt - 1 / X.o.T), l.c.Tt);
      const later = l === F && hold > 1 && (oldComesLater(F) || oldMeetsMoon(F, R) || oldMeetsStation(F, R) || oldMeetsMoonStation(F, R));
      if (later) sh += hold;
      r.E = l.kind == "cross" ? l.E0 + sh : l.e0 + sh - (l.kind == "hop" ? 0 : l.Y.dn);
      if (l === F && hold > 1 && !later) {
        r.nb = hl || 1;
        r.Tb = hold / r.nb;
        r.hold = !hl;
        sh += hold;
      }
      r.dock = l.e0 + sh;
      const T = l.Y.o.T,
        e = near(r.dock - l.e0, T);
      r.off = (Math.abs(e) / T) * 360;
      const aim = l === F && (hold > 1 || oldTurnsIn(F)) && !(l.c.m2 && !l.Y.g);
      // from the undock on the two stand to each other as in the flight
      r.miss = past && R.legs.indexOf(l) > R.cr && (((!past.m || both) && l === past.l) || l.Y.o == F.Y.o || (l.Y.g && l.Y.b == past.m))
        ? 0
        : lost(l, F, l === F ? sh - hold : sh)
        ? 1e9
        : l.kind == "hop" || aim || down || (l === l0 && undock != null) || (l !== F && F && l.Y.b == F.c.k2 && oldLandsToo(F, R))
          ? 0
          : r.off > (l.Y.g ? 5.01 : 3.01)
            ? ((Math.abs(e) * TAU) / T) * (l.Y.g ? O[l.Y.b].R * Math.cos(l.Y.lat * RAD) : l.Y.o.r)
            : 0;
      if (l === tl) sh += st;
      if (l === l0) {
        const u = near(r.L - l.s0, X.o.T);
        // a turned start: the pad stands to the turned path as in the flight
        r.miss0 =
          !(sun && (sun.turn || sun.slow)) && (Math.abs(u) / X.o.T) * 360 > 3.01 && l.kind != "hop"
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
  R.fleet = fleet;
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
// ---- the same in words, under the names of docs/dev/route-and-loop-rules.md. old: what today's game does; left out where that is
// not worked out. st: how much of the ideal rule is built.
const GAME = {
  "ground-to-station": {
    old: "Launches when the station passes over the launch site. The whole flight is turned, as recorded, with every lap that it waited in a low orbit. The last coast is bent a little, so that the ship reaches the station where it is.",
    st: "Built, for looped missions too, also the wait in a low orbit for a station that seldom passes the launch site. Leaving out laps that the flight waited in a low orbit is not built.",
  },
  "station-to-station": {
    old: "Leaves the real station and circles until the next one is in place, with up to 2% extra fuel. The last coast is bent a little, so that the ship reaches the next one where it is.",
    st: "Built for a route round one body. A looped mission that starts at the first station waits until both line up, and never circles.",
  },
  "next-station": {
    old: "Waits docked, then circles until the next station is in place, with up to 2% extra fuel. When the path turned with the station it leaves gets there sooner and the ship stays docked no longer, it waits docked for that instead, at least 10 seconds.",
    st: "Built for a route round one body. A looped mission waits docked at every station for the next one, and never circles; of a stay longer than a lap it leaves out all but one lap first. While docked the ship stands on the real station's port and leaves from there, for routes and looped missions (not in flights recorded without a place beside the station). When you turned that port since the recording, the ship docks where it is now.",
  },
  "orbit-to-landing": {
    old: "Waits until the station and the ground below are both back near their recorded places. Read from the code, not flown.",
    st: "Built for a flight that comes from a station and meets no other one, for looped missions too. A looped mission that starts free in a level orbit lands within one lap.",
  },
  "planet-to-own-moon": {
    old: "Waits until the moon is back at its recorded place.",
    turned: "Launches when the moon stands over the launch site as recorded. The whole flight is turned to where the moon is now.",
    st: "Built from the ground to the ground, and with a station at either end or both, out and home, for looped missions too, also when the flight comes up to its station from the ground or goes down from it. A flight from the ground of a moon to a station round its planet and back is timed too. A second stop round the planet before the moon, or another one after it, is not.",
  },
  "planet-to-tilted-moon": {
    old: "Waits until the moon is back at its recorded place.",
    turned: "Launches when the moon stands over the launch site as recorded. The whole flight is turned to where the moon is now, with one burn on the way to meet it.",
    st: "Built from the ground to the ground, and with a station at either end or both, out and home, for looped missions too, also when the flight comes up to its station from the ground or goes down from it. A flight from the ground of a moon to a station round its planet and back is timed too. A second stop round the planet before the moon, or another one after it, is not.",
  },
  "moon-to-moon": {
    old: "Waits until both moons are back at their recorded places.",
    turned: "Launches each time the two moons stand to each other as recorded. The whole flight is turned to where one of them is now, with one burn on the way where the other one goes round tilted or stretched.",
    st: "Built. With a stop at a station the game launches when that station fits too, more often than shown here.",
  },
  "planet-to-planet": {
    old: "A new path for every launch window, the cheapest one within 20% of the recorded flight time. Waits far out from the target until the place there fits. A flight that lands after a dock at a tilted or stretched station (level here) stays docked there until the landing place has come round.",
    st: "The launch windows and the flight time are built, and the arrival at a station or a landing place without a wait, or docked at a tilted station until the landing place fits. A flight that circled in a level orbit before it landed comes down within one lap. Waiting in a flown orbit for a station is not built.",
  },
  "station-to-planet": {
    old: "A new path for every launch window, the cheapest one within 20% of the recorded flight time. Waits far out from the target until the place there fits.",
    st: "Built, without circling at either end.",
  },
  "moon-to-planet": {
    old: "Shown as if the flight circled the planet first: a new path for every launch window. Without that orbit it is flown as recorded. The game leaves when the moon is back in its place near a window (from Ike, Gilly, Bop and Pol with one small burn on the way out, a big one from Gilly; from Tal, a moon of a moon, with two small ones), then arrives when the station or the base there has come round.",
    st: "Built.",
  },
  "planet-to-far-moon": {
    old: "A new path for every launch window, aimed at the planet, the cheapest one within 20% of the recorded flight time. Arrives when the moon is in place, and one burn on the way meets a moon on a tilted or stretched orbit. A flight that first circled round the planet over its equator waits for the moon in that orbit. Down to Gilly the landing place is in place too. A station round that moon is in place at the dock too, unless the flight also lands on that moon. A flight that docks with a station of the planet on the way waits docked there until the moon is in reach. A few launches wait far out until the moon is in place.",
    st: "Built. The wait in an orbit round the planet on the way is built, docked at a station of the planet too, also with a station round the moon after it, but not down to Gilly.",
  },
  "ground-to-ground": {
    old: "Leaves at once, as recorded.",
    st: "Built.",
  },
  "moon-to-far-moon": {
    old: "A new path for every launch window, aimed at the planet, the cheapest one within 20% of the recorded flight time. Leaves when the moon it starts from is back in its place. Waits far out until the other moon is back at its recorded place.",
    st: "Not built.",
  },
  "to-sun-orbit": {
    st: "Built: the station is timed like a planet, also on the way from one such station to another.",
  },
  "own-ship": {
    st: "Built: no lap is left out or added while the lander is away.",
  },
  "past-a-far-moon": {
    st: "Built for one moon passed before a level station round its planet, or before a landing on it. The picture shows the path past the moon in a simple form.",
  },
  "fits-no-rule": {
    old: "Turns every part near a planet and aims the paths round the Sun anew, for a launch that fits cleanly. This picture still shows the older game: flown as recorded, with the planets where they happen to be.",
    st: "Built, with the stations it leaves or docks with. A moon passed on the way is not always met.",
  },
  "moons-of-jool": {
    old: "Waits far out from Jool, at most 9.8 days, until the three moons are in place, then flies the recorded path.",
    st: "Built, except the choice of the windows and the arrival without a wait. That choice is a proposal.",
  },
};
// Today's game times only a part of a route: the trip to the first other body, else the first station, or every trip
// between stations. The rest is flown as recorded. This says for one trip what runsOld does.
function today(R, l, i, text) {
  const l0 = R.legs[0],
    X = l0.X,
    F = R.legs[R.cr],
    both = (l) => l.kind == "same" && !l.X.g && !l.Y.g,
    none = "As recorded, not timed.",
    // a route from the ground that is not turned (oldTurned) keeps its launch windows
    windows = "Waits for a day when the station is back at its recorded place. May add up to 10 laps in a low orbit.",
    // on a trip to a moon the launch waits for the first station and for every ground elsewhere too (fits in runsOld)
    st1 = R.P.find((s, j) => j && !s.g && s.o != X.o),
    fits = (p) => F.c.anc != "Sun" && (p.g ? !(X.g && p.b == X.b) : p === st1 && !(p.b == X.b && !X.g));
  if (l.kind == "hop")
    return i || R.legs.every((z) => z.kind == "hop") ? text : "As recorded. The launch waits for a later trip.";
  const there = oldMeeting(R);
  if (there && l === there.up) return "Launches when the station passes over the launch site, the last time that leaves time for the moon. The flight up to it is turned with the ground.";
  if (there && l === there.down) return "As recorded, down to its place: the station was left as it stands over it.";
  if (there && (l === there.on || l === there.off) && locked(l.X.b)) return "As recorded: the ground turns with the moon.";
  if (there && l === there.on) return "The ship circles until the landing place has come round under it, then lands on its place.";
  if (there && l === there.off) return "Leaves so that the station is in place on arrival. The ship circles until it can go to it.";
  if (there) {
    const { X, Y } = l,
      p = l === there.out ? X : Y,
      it = p.g ? (p == X ? "launch site" : "landing place") : "station",
      moon = l === there.out ? "Leaves so that " + (Y.g ? "the moon is" : "the moon and the station there are") + " in place on arrival." : "Leaves the moon after the stay of your flight.";
    return `${moon} The whole flight is turned to where the moon is now. ` +
      (p.g && on(l, p == X ? "dep" : "arr")
        ? p == X
          ? "What is left, less than a lap, is waited in the low orbit of your flight."
          : "Circles in its last orbit until the landing place is under it."
        : p == X && !p.g
          ? there.up
            ? "The ship circles in the station's orbit until then, and the way there takes up to 5% longer or shorter."
            : "The ship first circles up to a lap in the station's orbit, and the way there takes up to 5% longer or shorter."
          : `The way takes up to 5% longer or shorter and is bent a little, so that the ${it} is in place too. A launch that needs too big a burn for that is left out.${l === there.home && there.down ? " The ship circles there until it passes over the landing place." : ""}`);
  }
  if (oldRound(R)) {
    const ground = locked(l.X.g ? l.X.b : l.Y.b) ? "" : l.X.g ? " It first circles the moon until the ground it left fits." : " The part of the flight at the moon turns with the ground there, or the ship circles until its place is under it.",
      rest = Math.abs(O[l.X.g ? l.X.b : l.Y.b].plane.inc) < 0.02 ? "The rest, less than a lap, is waited beside the station." : "The way takes up to 5% longer or shorter for that and is bent a little.";
    return `${l.X.g ? "Leaves so that the station is in place on arrival." : "Leaves the station after the stay of your flight."} The way is turned to where the moon is ${l.X.g ? "when the ship leaves it" : "when the ship comes back"}. ${rest}${ground}`;
  }
  if (F && oldTurned(R)) return l === F ? GAME[situation(l, 0)].turned : "Turned with the launch, so it ends at its recorded place.";
  if (F) {
    if (l === F && oldTurnsIn(l)) text = text.replace(/ Waits far out .*$/, " Its recorded way in is turned to the landing place, with no wait.");
    if (l === F && oldComesLater(l)) text = text.replace(/ Waits far out .*$/, " Arrives up to a day of the target later, when the landing place has come round, with no wait.");
    if (l === F && oldMeetsMoon(l, R)) text = text.replace(/ Waits far out .*$/, l.c.C2[1] ? ` Arrives up to one lap of ${the(l.c.C2[1].m)} later, when both moons are in place, with no wait.` : " Arrives up to one lap of the moon later, when the moon is in place, with no wait.");
    if (l === F && oldMeetsStation(l, R)) text = text.replace(/ Waits far out .*$/, oldLandsToo(l, R) ? " Arrives up to 24 hours later, when the real station and the landing place are both in place, with no wait." : " Arrives up to one lap of the station later, when the real one is in place, with no wait.");
    if (oldMoonPast(F, R)?.l === l && !l.Y.g)
      return "Stays docked until the moon is in reach of the flown way there and the station round it is in place too, for some laps of the moon.";
    if (oldMoonPast(F, R)?.l === l) return "Stays docked until the moon is in reach of the flown way there, at most one lap of the moon.";
    if (oldStationPast(F, R)?.l === l) return "Stays docked until the next station is where the flown way there leads.";
    if (l === l0 && oldClimbs(R)) return "Lifts off on the last pass of the station over the launch site before the window, and waits docked there.";
    if (l === F && (oldLeavesStation(R) || oldClimbs(R))) return text + " Leaves the station less than one of its laps from the window.";
    if (l === F && oldMeetsMoonStation(l, R)) text = text.replace(/ Waits far out .*$/, " Arrives up to one lap of the moon later, when the moon and the station are in place, with no wait.");
    if (l === F) {
      const p = l.c.turn && l.c.anc == "Sun" && l.c.k1 ? planetTrip(R) : null,
        old = p && oldPlanet({ ...p, due: 0 }),
        days =
          old && old.late
            ? ` The flight is nearly as long as the time between two windows, so the ship leaves up to one day of ${the(l.c.k1)} early and waits far out from there.`
            : old && !old.exact
            ? old.drifts
              ? ` The windows are rounded to whole days of ${the(l.c.k1)}, so they drift.`
              : ` The ship leaves on the whole day of ${the(l.c.k1)} nearest to its window.`
            : p && p.turn
              ? ` The ship leaves at the hour its ground points it the right way, within half a day of ${the(l.c.k1)} of the window's best one, with no wait.`
              : p && p.slow
                ? ` The ship leaves at the hour its ground points it the right way, up to 0.3 of a day of ${the(l.c.k1)} beside the window, with no wait.`
                : "";
      return (l.X.g || l.c.m1 || R.P.some((p) => p.o == l.X.o && fits(p)) ? text : text + " The station it leaves is not timed.") + days;
    }
    return fits(l.Y) ? `The launch also waits until ${l.Y.g ? "this ground" : "this station"} is back at its recorded place.` : none;
  }
  if (oldByGround(R))
    return [
      "Leaves when the station passes over the landing place as recorded, so the ship lands on its place.",
      on(l, "dep")
        ? "Takes off at once and circles in the low orbit of your flight until the station is in place."
        : "Waits on the ground until the station passes over it as recorded.",
      "Circles in its last orbit until the landing place is under it.",
    ][i] + (i == 1 ? " When it would get there as soon from the next time the first station comes by, waits docked at that one instead." : "");
  if (oldDown(R))
    return i ? "Turned with the launch, so it ends at its place." : "Leaves when the station passes over the recorded ground, about once per lap. The whole flight is turned with the ground, so the ship lands on its place.";
  if (oldLowOrbit(R))
    return i ? "Circles in its last orbit until the landing place is under it." : "Takes off at once and circles in the low orbit of your flight until the station is in place.";
  if (both(l0) || (i && oldTurned(R)))
    return both(l) && (!i || oldNext(R))
      ? i > 1 ? "Waits docked for whole laps until the next station is in place." : text
      : both(l0) || !(l.Y.g || l.Y.o == R.P[1].o)
        ? none
        : "Turned with the launch, so it ends at its recorded place.";
  const ti = R.P.findIndex((s, j) => j && !s.g && s.o != X.o && s.b == X.b);
  if (ti < 0) return !X.g && l.Y.g ? (i ? "The launch also waits for this ground." : text) : none;
  if (i < ti - 1) return `As recorded. The launch waits until ${ti < 9 ? "stop " + R.P[ti].o.no : "a later stop"} is in place.`;
  if (i == ti - 1)
    return X.g ? (oldTurned(R) ? text : windows) : "Leaves after whole laps of the first station, and adds laps until this station is in place.";
  if (X.g && !l.X.g && l.Y.g && l.Y.b == X.b)
    return "As recorded. After added or left out laps it first circles until its place is under it: less than a lap in a level orbit.";
  return i == ti && both(l) && !X.g ? "Waits docked, then adds laps until the next station is in place." : none;
}
// a way in past a moon, then down to the ground of its planet
const PASSES =
  "Turns the way in so that the ship lands on its place, and meets the moon with a small burn on the way to it and one on the way from it. Past a moon that goes round at its own pace it arrives up to one lap of the moon later.";
// what the table of the page says about trip i: today's rule, and how much of the ideal one is built
function game(R, l, i, id) {
  const { old = "Not worked out.", st } = GAME[id],
    ground = oldByGround(R);
  return {
    old: l.past && l.Y.g ? PASSES : !GAME[id].old || l.tour ? old : today(R, l, i, old),
    st: ground && i < 2
      ? "Built, for looped missions too, for a flight from one station by the ground to another. A third station is not timed."
      : oldDown(R)
      ? "Built, for looped missions too."
      : id == "ground-to-station" && !oldTurned(R)
        ? "Built only for a route that stays round this body, with no stop on the ground on the way except between two stations. Leaving out laps that the flight waited in a low orbit is not built."
        : st,
  };
}
// Routes that this view does not work out, and loops that are not timed like a route: a loop with three stops, or one that goes to a
// station round the body it starts at, waits until all of them are back at their places, or takes only every second pass.
const notToday = (R) =>
  R.P.some((p) => p.own || p.past || p.tour || p.b == DOT) || (loops() && (R.P.length > 2 || (R.P[0].b == R.P[1].b && !R.P[1].g)));
