// node check/depot.js: the tab "Shared depot". Exit code 1 when something is wrong.
require("./rules.js")("depot.js");
require("vm").runInThisContext("globalThis.D = { share, tally, SHARED }");
const { share, tally, SHARED } = globalThis.D;
let bad = 0,
  n = 0;
const say = (ok, what) => (n++, ok || (bad++, console.log("wrong:", what)));
// Ships of each route when who comes first takes it, with a load always kept (the rule of 2027-01-01, docs/dev/plans/plan-route-priority.md, section 4),
// and by the rule; then the longest stop of the first route by the rule.
const RULES = ["none", "kept", "turns"],
  ROWS = [
    "2221/0 2155/10 2155/10 15",
    "2221/0 1706/10 1706/10 105",
    "2221/0 347/10 347/10 503",
    "83/0 16/10 16/10 400",
    "50/0 16/5 16/5 620",
    "9/0 2/1 2/1 3998",
    "2221/0 2221/0 2221/0 3",
    "2221/0 2171/10 2171/10 12",
    "2221/0 2216/0 2221/0 3",
    "400/0 279/40 279/40 4",
    "2221/0/0 1718/130/10 1728/127/10 20",
    "9/10 9/10 9/10 401",
    "400/10 400/10 400/10 10",
    "40/0 0/20 10/20 40",
    "40/0 0/0 20/20 20",
    "40/0 0/0 40/0 10",
    "2221/0 2221/0 2155/10 15",
    "2221/0 2221/0 2188/5 15",
    "2221/0 2221/0 1274/5 404",
    "40/40/0 0/0/13 10/10/10 50",
  ];
say(ROWS.length == SHARED.length, "an example has no row");
SHARED.forEach(([name, s], i) => {
  const now = RULES.map((rule) => tally(s, rule)),
    got = [...now.map((x) => x.all.map((r) => r.left).join("/")), Math.round(now[2].stop)].join(" ");
  say(got == ROWS[i], `${name}: ${got} instead of ${ROWS[i]}`);
});
// Made-up depots, the same ones for each rule (mulberry32: the same numbers on every machine, without a short period)
let state = 9;
const rnd = () => {
    state = (state + 0x6d2b79f5) | 0;
    let t = Math.imul(state ^ (state >>> 15), 1 | state);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  },
  u = (a, b) => a + (b - a) * rnd(),
  g = (a, b) => a * (b / a) ** rnd();
// What each of two routes flies of the launches it makes when it has the depot for itself, in percent: A is rare, B frequent. A is at +1, or both are at 0
// and A waits for a planet window.
for (const [hand, number, want] of [
  [0, 1, "33/98 98/53 97/55"],
  [0, 0, "32/98 32/98 94/56"],
  [1, 1, "35/91 89/50 88/50"],
]) {
  const sum = RULES.map(() => [0, 0]);
  for (let k = 0; k < 200; k++) {
    const every = g(5, 400),
      load = g(200, 4000),
      often = every / g(3, 100),
      small = load * g(0.05, 0.8),
      rich = g(1, 6),
      feed = [],
      once = [];
    if (!hand) {
      const e = every * g(0.01, 1);
      feed.push({ first: e * rnd(), every: e, amount: (load / every) * e * rich });
    } else
      for (let t = 0; t < every * 12; ) {
        const gap = every * g(0.05, 2);
        once.push({ t: (t += gap), amount: (load / every) * gap * rich * g(0.5, 2) });
      }
    const A = { name: "A", p: number, planet: 1, every, first: every * u(0.5, 1), load, flight: every * g(0.02, 0.8) },
      B = { name: "B", p: 0, every: often, first: often * rnd(), load: small, flight: often * 0.5 },
      s = { end: every * 12, cap: load * g(1, 6), feed, once },
      alone = [A, B].map((r) => share({ ...s, routes: [r] }, "none")[0].left || 1);
    RULES.forEach((rule, i) =>
      share({ ...s, routes: [A, B] }, rule, (e) => {
        if (e.stock - e.promised < -1e-6 || e.stock > s.cap + 1e-6) say(false, `depot ${k}, ${rule}: ${e.stock} in it, ${e.promised} promised, tanks for ${s.cap}`);
        if (e.what == "go" && e.stock - e.promised < e.k - 1e-6) say(false, `depot ${k}, ${rule}: a ship leaves less than is kept`);
      }).forEach((r, j) => (sum[i][j] += r.left / alone[j])),
    );
  }
  const got = sum.map((x) => x.map((v) => Math.round(v / 2)).join("/")).join(" ");
  say(got == want, `filled by ${hand ? "hand" : "a route"}, A at ${number}: ${got} instead of ${want}`);
}
// Small depots, tanks of one to two loads of the important route: in how many of 400 no ship at all leaves in the second half of the time, and in how
// many some route never leaves then. fills: the less important route alone fills the second depot of the important one. taken: another less important
// route loads there, and a tanker fills it. full: the station of the important one is full (it never leaves, and is not counted). even: all at 0.
const SMALL = { fills: "77,77 0,0", taken: "0,268 0,0", full: "82,82 0,0", even: "0,230 0,0" };
for (const [kind, want] of Object.entries(SMALL)) {
  const got = ["kept", "turns"].map(() => [0, 0]);
  for (let k = 0; k < 400; k++) {
    const T = 10,
      second = g(0.2, 1),
      three = kind == "taken" || kind == "even",
      tanker = (need) => ((e) => ({ first: e * rnd(), every: e, amount: ((need * e) / T) * g(1, 3) }))(g(0.5, 10)),
      less = (name, from, load) => ({ name, p: 0, from, every: T, first: T * (0.1 + rnd()), load, flight: T * u(0.1, 0.9) }),
      A = less("A", 0, g(0.1, 1)),
      B = less("B", 1, second * g(0.1, 1)),
      I = { name: "I", p: kind == "even" ? 0 : 1, every: T, first: T, load: 1, flight: u(1, 9), ...(kind == "full" ? { station: 0 } : { also: second }) },
      s = { end: T * 80, cap: u(1, 2), feed: [tanker(1)], second: { cap: second * u(1, 2), feed: three ? [tanker(second * 0.2)] : [] }, routes: three ? [A, B, I] : [A, I] };
    if (!three && kind != "full") A.brings = A.load * 0.9;
    got.forEach((n, i) => {
      const late = new Set();
      share(s, ["kept", "turns"][i], (e) => e.what == "go" && e.t > s.end / 2 && late.add(e.r.name));
      if (!late.size) n[0]++;
      if (s.routes.some((r) => r.station !== 0 && !late.has(r.name))) n[1]++;
    });
  }
  say(got.join(" ") == want, `${kind}: ${got.join(" ")} instead of ${want}`);
}
// Two depots and three to five routes of any kind: how many of them never leave in the last 60% of the time, though they do when the others stay away
{
  const out = RULES.map(() => 0);
  let routes = 0;
  for (let k = 0; k < 200; k++) {
    const end = 3000,
      depot = () => ((e, cap) => ({ cap, feed: [{ first: e * rnd(), every: e, amount: e * g(0.02, 0.4) }] }))(g(1, 60), u(1, 3)),
      a = depot(),
      b = depot(),
      all = [...Array(3 + Math.floor(rnd() * 3))].map((_, i) => {
        const every = rnd() < 0.3 ? 10 : g(3, 50),
          load = g(0.1, 1),
          kind = rnd();
        return { name: "r" + i, p: Math.floor(rnd() * 3), planet: every > 25 ? 1 : 0, from: rnd() < 0.5 ? 0 : 1, every, first: every * rnd(), load, flight: every * u(0.1, 1.5), ...(kind < 0.3 ? { also: g(0.1, 1) } : kind < 0.55 ? { brings: load * 0.95 } : {}) };
      }),
      s = { end, ...a, second: b },
      late = (routes, rule) => share({ ...s, routes }, rule).filter((r) => r.lastGo > end * 0.4).map((r) => r.name),
      fly = all.filter((r) => late(all.filter((o) => o == r || o.brings), "none").includes(r.name));
    routes += fly.length;
    RULES.forEach((rule, i) => {
      const l = late(all, rule);
      out[i] += fly.filter((r) => !l.includes(r.name)).length;
    });
  }
  const got = `${out.join("/")} of ${routes}`;
  say(got == "19/70/0 of 789", `any routes: ${got} never leave any more`);
}
// The page itself: an address shows its setup and is written back, and a click on "Next launch" tells what each side does at that launch.
const page = require("./page.js")();
for (const h of ["#depot", "#depot&ex=11", "#depot&ex=17", "#depot&ex=18&r1=1,2000,400,300,0", "#depot&tank=4000,500&in=250,2&r0=-1,300,2,0.2&r1=0,1500,200,80"]) {
  page.go(h);
  const s = page.run("RT.depot");
  say("#depot" + s.link == h, `${h} is written back as #depot${s.link}`);
}
page.go("#depot");
for (let i = 0; i < 14; i++) page.press("dnext");
const told = (i) => page.get("dsay" + i).textContent;
say(/^Mun hop leaves with 300\. 700 in the depot/.test(told(0)), `day 14 today: ${told(0)}`);
say(/^Mun hop leaves with 300\. 2,500 in the depot/.test(told(1)), `day 14 with priority: ${told(1)}`);
page.press("dnext");
say(/^Mun hop waits: the depot keeps 2,000 for Duna supply\. It needs 300, and 200 is free\./.test(told(1)), `day 15 with priority: ${told(1)}`);
page.go("#depot&ex=18");
say(page.get("dttl").textContent == "Duna supply leaves 5 of 10 times instead of 0", page.get("dttl").textContent);
page.go("#depot&ex=7");
say(/^The tanks cannot hold a load of Duna supply/.test(page.get("dwhy").textContent), page.get("dwhy").textContent);
page.go("#depot");
say(page.get("dttl").textContent == "Duna supply leaves 10 of 10 times instead of 0", page.get("dttl").textContent);
console.log(`${n} checks, bad ${bad}`);
process.exit(bad ? 1 : 0);
