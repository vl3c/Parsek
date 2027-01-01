// node check/depot.js: the tab "Shared depot". Exit code 1 when something is wrong.
require("./rules.js")("depot.js");
require("vm").runInThisContext("globalThis.D = { share, tally, SHARED }");
const { share, tally, SHARED } = globalThis.D;
let bad = 0,
  n = 0;
const say = (ok, what) => (n++, ok || (bad++, console.log("wrong:", what)));
// The examples of docs/dev/plans/plan-route-priority.md, section 4: ships of each route without priority and with one load kept, and the longest stop
// of the first route with it.
const ROWS = [
  [[2221, 0], [2155, 10], 15],
  [[2221, 0], [1706, 10], 105],
  [[2221, 0], [347, 10], 503],
  [[83, 0], [16, 10], 400],
  [[50, 0], [16, 5], 620],
  [[9, 0], [2, 1], 3998],
  [[2221, 0], [2221, 0], 3],
  [[2221, 0], [2171, 10], 12],
  [[2221, 0], [2216, 0], 15],
  [[400, 0], [279, 40], 4],
  [[2221, 0, 0], [1718, 130, 10], 20],
  [[9, 10], [9, 10], 401],
  [[400, 10], [400, 10], 10],
];
say(ROWS.length == SHARED.length, "an example has no row");
SHARED.forEach(([name, s], i) => {
  for (const [k, keeps] of [false, true].entries()) {
    const r = tally(s, keeps),
      got = r.all.map((x) => x.left);
    say("" + got == "" + ROWS[i][k], `${name}, kept ${keeps}: ${got} instead of ${ROWS[i][k]}`);
    if (k) say(Math.round(r.stop) == ROWS[i][2], `${name}: longest stop ${r.stop} instead of ${ROWS[i][2]} days`);
  }
  // equal numbers change nothing
  const flat = { ...s, routes: s.routes.map((r) => ({ ...r, p: 0 })) },
    as = (keeps) => "" + share(flat, keeps).map((r) => r.left);
  say(as(true) == as(false), `${name}: with equal numbers it is not as without priority`);
});
// Made-up depots, the same ones for each rule: what each route flies of the launches it makes when it has the depot for itself, in percent
let seed = 11;
const rnd = () => (seed = (seed * 1103515245 + 12345) % 2147483648) / 2147483648,
  from = (a, b) => a * (b / a) ** rnd();
for (const [hand, want] of [
  [0, [[34, 98], [97, 54]]],
  [1, [[42, 92], [91, 50]]],
]) {
  const sum = [false, true].map(() => [0, 0]);
  let played = 0;
  for (let k = 0; k < 2500; k++) {
    const every = from(5, 400),
      load = from(200, 4000),
      often = every / from(3, 100),
      small = load * from(0.05, 0.8),
      rich = from(1, 6),
      feed = [],
      once = [];
    if (!hand) {
      const e = every * from(0.01, 1);
      feed.push({ first: e * rnd(), every: e, amount: (load / every) * e * rich });
    } else
      for (let t = 0; t < every * 12; ) {
        const g = every * from(0.05, 2);
        once.push({ t: (t += g), amount: (load / every) * g * rich * from(0.5, 2) });
      }
    const A = { name: "A", p: 1, every, first: every * (0.5 + rnd() * 0.5), load, flight: every * from(0.02, 0.8) },
      B = { name: "B", p: 0, every: often, first: often * rnd(), load: small, flight: often * 0.5 },
      s = { end: every * 12, cap: load * from(1, 6), feed, once },
      alone = [A, B].map((r) => share({ ...s, routes: [r] }, false)[0].left);
    if (!alone[0] || !alone[1]) continue;
    played++;
    [false, true].forEach((keeps, i) => {
      share({ ...s, routes: [A, B] }, keeps, (e) => {
        if (e.stock - e.promised < -1e-6 || e.stock > s.cap + 1e-6) say(false, `depot ${k}, kept ${keeps}: ${e.stock} in it, ${e.promised} promised, tanks for ${s.cap}`);
        if (e.what == "go" && e.r.p == 0 && e.stock - e.promised < e.k - 1e-6) say(false, `depot ${k}, kept ${keeps}: a less important ship leaves less than is kept`);
      }).forEach((r, j) => (sum[i][j] += r.left / alone[j]));
    });
  }
  say(played == 2500, `${played} depots played`);
  sum.forEach((x, i) => say("" + x.map((v) => Math.floor((v / played) * 100 + 0.5 + 1e-9)) == "" + want[i], `${hand ? "filled by hand" : "filled by a route"}, kept ${!!i}: ${x.map((v) => ((v / played) * 100).toFixed(2))} instead of ${want[i]}`));
}
// The page itself: an address shows its setup and is written back, and a click on "Next launch" tells what each side does at that launch.
const page = require("./page.js")();
for (const h of ["#depot", "#depot&ex=11", "#depot&tank=4000,500&in=250,2&r0=-1,300,2,0.2&r1=0,1500,200,80"]) {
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
say(page.get("dttl").textContent == "Duna supply leaves 10 of 10 times instead of 0", page.get("dttl").textContent);
console.log(`${n} checks, bad ${bad}`);
process.exit(bad ? 1 : 0);
