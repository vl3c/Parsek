// A depot that several supply routes load from, and which ship may leave when it does not hold enough for all of them. Times in days from the
// start, cargo in units. As in the game, a ship leaves when the depot has its whole load less what ships on their way still take, and the depot
// pays when the ship docks. kept: true as in the game, when the depot keeps one load of a more important route (owner, 2027-01-01), false as without priority.
// docs/dev/route-and-loop-rules.md has the rule in words.
// s: { end, cap, start, feed: [{ first, every, amount }], once: [{ t, amount }], routes: [{ name, p, first, every, load, flight, burn, back,
// station, used: [{ t, amount }], off }] }. A higher p is more important. burn: units the ship itself uses up, back: units it brings to the depot, station: the room
// its stations have at the start, used: room that comes free there. seen gets every moment at which something changed at the depot.
function share(s, keeps, seen) {
  const EPS = 1e-6,
    all = s.routes.map((r) => ({ burn: 0, back: 0, used: [], ...r, room: r.station ?? Infinity, left: 0, home: 0, short: false, air: [], last: null })),
    low = Math.min(...all.map((r) => r.p)),
    total = (list, f) => list.reduce((x, o) => x + f(o), 0),
    coming = (r) => total(r.air, (a) => a.load),
    promised = () => total(all, coming),
    wants = (r) => Math.min(r.load, r.room - coming(r)),
    flies = (r, t) => !(r.off && r.off(t));
  let stock = s.start || 0,
    kept = 0;
  const list = [],
    add = (t, order, e) => t <= s.end && list.push({ t, order, ...e });
  for (const f of s.feed || []) for (let n = 0; f.first + n * f.every <= s.end; n++) add(f.first + n * f.every, 0, { in: f.amount });
  for (const o of s.once || []) add(o.t, 0, { in: o.amount });
  for (const r of all) {
    for (let n = 0; r.first + n * r.every <= s.end; n++) {
      const t = r.first + n * r.every;
      add(t, 2 - r.p / 1e3, { go: r });
      add(t + r.flight, 1, { dock: r, of: t });
    }
    for (const u of r.used) add(u.t, 0, { use: r, amount: u.amount });
  }
  list.sort((a, b) => a.t - b.t || a.order - b.order);
  // what stays in the depot for the more important route o: its full load, or what its stations have room for when the tanks cannot hold that
  function whole(o) {
    const now = Math.max(0, wants(o)) + o.burn;
    return o.load + o.burn <= s.cap ? o.load + o.burn : wants(o) > EPS && now <= s.cap ? now : 0;
  }
  function keep(r, t, want) {
    const above = !keeps ? [] : all.filter((o) => o.p > r.p && flies(o, t) && r.back <= r.load && whole(o) > 0),
      tight = promised() + total(above, whole) + want > s.cap;
    return total(above, (o) => {
      // the launch of this very moment was checked just before this one, so the next one is the one after it
      const next = o.first + Math.max(0, Math.floor((t - o.first) / o.every + 1e-9) + 1) * o.every,
        from = Math.max(next - o.every, o.air.length || o.last == null ? -Infinity : o.last),
        early = (t - from) / (next - from) < 0.5;
      return (tight || wants(o) <= EPS) && early && !o.short ? 0 : whole(o);
    });
  }
  const note = (t, what, r, more) => seen && seen({ t, what, r, stock, promised: promised(), kept, ...more });
  for (const e of list) {
    if (e.in) {
      stock = Math.min(s.cap, stock + e.in);
      note(e.t, "fill");
    } else if (e.use) e.use.room += e.amount;
    else if (e.dock) {
      const r = e.dock,
        i = r.air.findIndex((a) => a.of == e.of);
      if (i < 0) continue;
      const [a] = r.air.splice(i, 1);
      stock = Math.min(s.cap, stock - a.load + r.back);
      r.room -= a.load - r.burn;
      r.last = e.t;
      note(e.t, "dock", r, { load: a.load });
    } else {
      const r = e.go,
        cargo = wants(r),
        want = cargo + r.burn,
        k = keep(r, e.t, want),
        free = stock - promised() - k,
        open = flies(r, e.t),
        go = open && cargo > EPS && free >= want - EPS;
      if (r.p == low) kept = k;
      if (go) {
        r.left++;
        r.short = false;
        r.air.push({ of: e.t, load: want });
        r.last = e.t;
      } else {
        r.home++;
        if (open && cargo > EPS) r.short = true;
      }
      note(e.t, go ? "go" : "stay", r, { load: want, k, free: Math.max(0, free), why: go ? "" : !open ? "paused" : cargo <= EPS ? "full" : k > 0 && free + k >= want - EPS ? "kept" : "empty" });
    }
  }
  return all;
}
// how often each route left, out of its launches, and the longest time without a ship of the first one
function tally(s, keeps, seen) {
  let last = 0,
    stop = 0;
  const all = share(s, keeps, (e) => {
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
  DUNA = { name: "Duna supply", p: 1, every: 400, first: 400, load: 2000, flight: 300 },
  TANKER = { first: 2, every: 3, amount: 500 },
  DEPOT = (o) => ({ end: 4000, cap: 6000, start: 0, feed: [TANKER], routes: [HOP, DUNA], ...o }),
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
  ];
