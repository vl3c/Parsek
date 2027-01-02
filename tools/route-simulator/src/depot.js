// A depot that several supply routes load from, and which ship may leave when it does not hold enough for all of them. Times in days from the
// start, cargo in units. As in the game, a ship leaves when the depot has its whole load less what ships on their way still take, and the depot
// pays when the ship docks. rule: "none" = the ship that comes first takes what it needs, "kept" = the depot always keeps one load of a more
// important route (1.0.7 as merged on 2027-01-01), "turns" = the depot saves for the route that is first in line, and who stays home gets a turn.
// docs/dev/route-and-loop-rules.md has the rule in words.
// s: { end, cap, start, feed: [{ first, every, amount }], once: [{ t, amount }], routes: [{ name, p, planet, first, every, load, flight, burn, back,
// station, used: [{ t, amount }], off }] }. A higher p is more important. planet: its ship waits for a planet window. burn: units the ship itself uses
// up, back: units it brings to the depot, station: the room its stations have at the start, used: room that comes free there. second: { cap, start,
// feed } is another depot: a route with from: 1 loads there, also is what a route takes from the other depot too, brings what it takes to the other one.
// seen gets every moment at which something changed at the first depot.
const TURN = 3; // the routes ahead take this many loads of one that stays home, then it is its turn; at the same number one load
function share(s, rule, seen) {
  const EPS = 1e-6,
    fresh = () => ({ missed: 0, since: null, short: [false, false], turn: [0, 0], same: [0, 0] }),
    all = s.routes.map((r) => ({ burn: 0, back: 0, from: 0, also: 0, brings: 0, used: [], ...r, room: r.station ?? Infinity, left: 0, home: 0, why: "", air: [], last: null, lastGo: 0, ...fresh() })),
    low = Math.min(...all.map((r) => r.p)),
    total = (list, f) => list.reduce((x, o) => x + f(o), 0),
    coming = (r) => total(r.air, (a) => a.load),
    promised = (d) => total(all, (r) => (r.from == d ? coming(r) : r.air.length * r.also)),
    wants = (r) => Math.min(r.load, r.room - coming(r)),
    flies = (r, t) => !(r.off && r.off(t)),
    cap = [s.cap, (s.second || {}).cap || 0],
    stock = [s.start || 0, (s.second || {}).start || 0],
    put = (d, v) => (stock[d] = Math.min(cap[d], stock[d] + v)),
    gives = (r, d) => (r.from == d ? r.back > r.load : r.brings > r.also), // it brings the depot more than it takes
    takes = (r, d) => (r.from == d ? r.load + r.burn : r.also);
  let kept = 0;
  const list = [],
    add = (t, order, e) => t <= s.end && list.push({ t, order, ...e });
  [s.feed, (s.second || {}).feed].forEach((feed, d) => {
    for (const f of feed || []) for (let n = 0; f.first + n * f.every <= s.end; n++) add(f.first + n * f.every, 0, { in: f.amount, d });
  });
  for (const o of s.once || []) add(o.t, 0, { in: o.amount, d: 0 });
  for (const r of all) {
    for (let n = 0; r.first + n * r.every <= s.end; n++) {
      const t = r.first + n * r.every;
      add(t, 2 - r.p / 1e3, { go: r });
      add(t + r.flight, 1, { dock: r, of: t });
    }
    for (const u of r.used) add(u.t, 0, { use: r, amount: u.amount });
  }
  list.sort((a, b) => a.t - b.t || a.order - b.order);
  // what stays in depot d for o: its full load, or what its stations have room for when the tanks cannot hold that
  function whole(o, d) {
    if (o.from != d) return o.also <= cap[d] ? o.also : 0;
    const now = Math.max(0, wants(o)) + o.burn;
    return o.load + o.burn <= cap[d] ? o.load + o.burn : wants(o) > EPS && now <= cap[d] ? now : 0;
  }
  // how far o is in its wait for its next launch, 0 to 1. A launch of this very moment that was not checked yet is its next one.
  function waited(o, t) {
    const next = o.first + (o.left + o.home) * o.every,
      from = Math.max(next - o.every, o.air.length || o.last == null ? -Infinity : o.last);
    return (t - from) / (next - from);
  }
  // ---- "kept": one load of each more important route
  function keepOne(r, t, want, d) {
    const above = gives(r, d) ? [] : all.filter((o) => o.p > r.p && flies(o, t) && whole(o, d) > 0),
      tight = promised(d) + total(above, (o) => whole(o, d)) + want > cap[d];
    return above.map((o) => [o, (tight || wants(o) <= EPS) && waited(o, t) < 0.5 && o.why !== d ? 0 : whole(o, d)]);
  }
  // ---- "turns": the line at a depot. First who has its turn, who waits longest before the others; then the higher number; at the same number a ship
  // that waits for a planet window; then, at the same number, who stayed home while a load of its own was taken.
  const over = (q, r) => q.p > r.p || (q.p == r.p && !!q.planet && !r.planet),
    due = (q, d) => q.missed > 0 && q.turn[d] >= 1 - EPS,
    even = (q, d) => q.missed > 0 && q.same[d] >= 1 - EPS;
  function before(q, r, d) {
    if (due(q, d) || due(r, d)) return due(q, d) && (!due(r, d) || q.since < r.since);
    return over(q, r) || (!over(r, q) && even(q, d) && (!even(r, d) || q.since < r.since));
  }
  function keepTurns(r, t, want, d) {
    if (gives(r, d)) return [];
    // it brings what a route before it in the line waits for: it stands where that one stands
    let as = r;
    for (const q of all) {
      const e = 1 - d,
        brings = r.from == e ? r.back - r.load : r.brings;
      if (q !== r && takes(q, d) > 0 && before(q, as, d) && wants(q) > EPS && brings > 0 && takes(q, e) > 0 && (stock[e] - promised(e) < takes(q, e) - EPS || (q.missed && q.short[e]))) as = q;
    }
    const ahead = all.filter((q) => q !== r && q !== as && flies(q, t) && takes(q, d) > 0 && before(q, as, d) && wants(q) > EPS && whole(q, d) > 0),
      tight = promised(d) + total(ahead, (q) => whole(q, d)) + want > cap[d];
    return ahead.map((q) => {
      // Tanks too small for everything: saved for only a part of its wait. For a route ahead by its number or its window the second half, and all of it
      // after a launch lost for want of cargo; for one that has its turn the last quarter, then half, then all of it.
      const saves = over(q, r) ? (q.missed ? 1 : 0.5) : Math.min(1, 2 ** q.missed / 8),
        // it stayed home for want of cargo elsewhere: free until its next launch, after the launches 1, 2, 4 and 5, 8 to 11 ... in a row
        lent = q.missed && !q.short[d] && stock[d] - promised(d) >= whole(q, d) - EPS && q.missed < 1.5 * 2 ** Math.floor(Math.log2(q.missed));
      return [q, (tight && waited(q, t) < 1 - saves) || lent ? 0 : whole(q, d)];
    });
  }
  const keep = (r, t, want, d) => (rule == "none" ? [] : (rule == "kept" ? keepOne : keepTurns)(r, t, want, d)).filter(([, v]) => v > 0),
    sum = (k) => total(k, ([, v]) => v);
  // a ship left: what it takes counts for those that stayed home for want of it
  function count(r) {
    for (const d of [0, 1]) {
      if (!(takes(r, d) > 0)) continue;
      const passed = all.filter((q) => q !== r && q.short[d] && takes(q, d) > 0 && !over(q, r)),
        behind = passed.filter((q) => over(r, q)).length;
      for (const q of passed) {
        const loads = takes(r, d) / takes(q, d);
        if (over(r, q)) q.turn[d] = Math.min(1, q.turn[d] + loads / behind / (q.p < r.p ? TURN : 1));
        else q.same[d] = Math.min(1, q.same[d] + loads);
      }
    }
  }
  const note = (t, what, r, more) => seen && seen({ t, what, r, stock: stock[0], other: stock[1], promised: promised(0), kept, ...more });
  for (const e of list) {
    if (e.in) {
      put(e.d, e.in);
      if (!e.d) note(e.t, "fill");
    } else if (e.use) e.use.room += e.amount;
    else if (e.dock) {
      const r = e.dock,
        i = r.air.findIndex((a) => a.of == e.of);
      if (i < 0) continue;
      const [a] = r.air.splice(i, 1);
      put(r.from, r.back - a.load);
      put(1 - r.from, r.brings - r.also);
      r.room -= a.load - r.burn;
      r.last = e.t;
      note(e.t, "dock", r, { load: a.load });
    } else {
      const r = e.go,
        o = 1 - r.from,
        cargo = wants(r),
        want = cargo + r.burn,
        for_ = keep(r, e.t, want, r.from),
        k = sum(for_),
        free = stock[r.from] - promised(r.from) - k,
        open = flies(r, e.t),
        has = [stock[r.from] - promised(r.from) >= want - EPS, !r.also || stock[o] - promised(o) >= r.also - EPS],
        there = !r.also || stock[o] - promised(o) - sum(keep(r, e.t, r.also, o)) >= r.also - EPS,
        // why it stays home: nothing its station has room for, or the depot that has too little
        why = cargo <= EPS ? "full" : free < want - EPS ? r.from : there ? "" : o,
        go = open && why === "";
      if ((r.p == low || k > 0) && !r.from) kept = k;
      if (go) {
        r.left++;
        r.air.push({ of: e.t, load: want });
        count(r);
        Object.assign(r, { why: "", last: e.t, lastGo: e.t, ...fresh() });
      } else {
        r.home++;
        if (open) r.why = why;
        if (open && why !== "full") {
          r.since = r.missed++ ? r.since : e.t;
          // the depots that lack it; when none does, those that save it for others
          const lacks = has.includes(false) ? has : [free >= want - EPS, there];
          r.short = r.from ? [!lacks[1], !lacks[0]] : [!lacks[0], !lacks[1]];
        }
      }
      note(e.t, go ? "go" : "stay", r, {
        ...{ load: want, k, for: for_.map(([q]) => ({ name: q.name, turn: rule == "turns" && !over(q, r) })), free: Math.max(0, free) },
        why: go ? "" : !open ? "paused" : why === "full" ? "full" : why !== r.from ? "other" : k > 0 && free + k >= want - EPS ? "kept" : "empty",
      });
    }
  }
  return all;
}
// how often each route left, out of its launches, and the longest time without a ship of the first one
function tally(s, rule, seen) {
  let last = 0,
    stop = 0;
  const all = share(s, rule, (e) => {
    if (e.what == "go" && e.r.name == s.routes[0].name) {
      stop = Math.max(stop, e.t - last);
      last = e.t;
    }
    if (seen) seen(e);
  });
  return { all, stop: Math.max(stop, s.end - last) };
}
// ---- the examples of the plan
const HOP = { name: "Mun hop", p: 0, every: 1, first: 1, load: 300, flight: 0.2 },
  DUNA = { name: "Duna supply", p: 1, planet: 1, every: 400, first: 400, load: 2000, flight: 300 },
  TANKER = { first: 2, every: 3, amount: 500 },
  DEPOT = (o) => ({ end: 4000, cap: 6000, start: 0, feed: [TANKER], routes: [HOP, DUNA], ...o }),
  PAIR = (ferry, mun, second, ...more) => ({
    ...{ end: 400, cap: 1000, feed: [{ first: 2, every: 5, amount: 400 }], second },
    routes: [{ name: "Ferry", p: 0, every: 10, first: 8, load: 300, flight: 1, ...ferry }, ...more, { name: "Mun supply", p: 1, every: 10, first: 10, load: 800, flight: 3, ...mun }],
  }),
  uses = (amount, from) => [...Array(9)].map((_, i) => ({ t: 400 * i + from, amount })),
  SHARED = [
    ["A daily hop and a rare flight to Duna", DEPOT()],
    ["Tanks for 4,000", DEPOT({ cap: 4000 })],
    ["Tanks for 2,000, no more than Duna takes", DEPOT({ cap: 2000 })],
    ["Filled by hand, 2,500 every 400 days", DEPOT({ feed: [{ first: 20, every: 400, amount: 2500 }] })],
    ["Too little comes in, 1,500 in 400 days", DEPOT({ feed: [{ first: 2, every: 10, amount: 37.5 }] })],
    ["Never filled again, 2,800 in it", DEPOT({ feed: [], start: 2800 })],
    ["Duna takes 7,000, tanks for 6,000", DEPOT({ routes: [HOP, { ...DUNA, load: 7000 }] })],
    ["The same, its station has room for 1,500 each time", DEPOT({ routes: [HOP, { ...DUNA, load: 7000, station: 1500, used: uses(1500, 750) }] })],
    ["Duna's station is always full", DEPOT({ routes: [HOP, { ...DUNA, station: 0 }] })],
    ["Two routes round Kerbin", DEPOT({ end: 400, feed: [{ first: 0.5, every: 1, amount: 300 }], routes: [HOP, { ...DUNA, name: "Minmus supply", every: 10, first: 10, load: 900, flight: 4 }] })],
    ["Three routes, one more important than the other", DEPOT({ routes: [HOP, { ...DUNA, name: "Minmus supply", every: 30, first: 30, load: 1000, flight: 5 }, { ...DUNA, p: 2 }] })],
    ["Two routes to planets, tanks for 5,000", DEPOT({ cap: 5000, routes: [{ ...DUNA, name: "Eve supply", p: 0, first: 401 }, DUNA] })],
    ["The less important route fills the depot", DEPOT({ feed: [], start: 1500, routes: [{ name: "Mine run", p: 0, every: 10, first: 10, load: 100, back: 3000, flight: 5 }, DUNA] })],
    ["Both every 10 days, tanks for one and a quarter loads", PAIR({}, {})],
    ["The same, and the less important one fills the other's second depot", PAIR({ brings: 200 }, { also: 200 }, { cap: 400 })],
    ["The same as the first, and the station of the important one is full", PAIR({}, { station: 0 })],
    ["The daily hop and the flight to Duna, both at 0", DEPOT({ routes: [HOP, { ...DUNA, p: 0 }] })],
    ["The hop at +1, the flight to Duna at 0", DEPOT({ routes: [{ ...HOP, p: 1 }, { ...DUNA, p: 0 }] })],
    ["The same, tanks for 2,200", DEPOT({ cap: 2200, routes: [{ ...HOP, p: 1 }, { ...DUNA, p: 0 }] })],
    ["One less important route at each of its two depots", PAIR({}, { also: 200 }, { cap: 210, feed: [{ first: 1, every: 5, amount: 50 }] }, { name: "Hopper", p: 0, every: 10, first: 7, load: 50, from: 1, flight: 1 })],
  ];
