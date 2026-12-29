// node check/push.js: the tab "Pushed station". Exit code 1 when something is wrong.
require("./rules.js")("push.js");
let bad = 0,
  n = 0;
const say = (ok, what) => (n++, ok || (bad++, console.log("wrong:", what)));
require("vm").runInThisContext("globalThis.P = { flown, station, aim, follow, reachKm, pushedKm, gapOf, pushMost, reachMost, fly, len, add2, O, NAMES, hmin, hmax, useSystem }");
const { flown, station, aim, follow, reachKm, pushedKm, gapOf, pushMost, reachMost, fly, len, add2, O, NAMES, hmin, hmax, useSystem } = globalThis.P;
// The game's own numbers: the rows of Source/Parsek.Tests/LoopRules/SimulatorPushTests.cs. coast s, raised km, pushed m/s, change of speed m/s
for (const [coast, raise, push, cost] of [
  [900, 5, 0, 21.8],
  [900, 20, 0, 86.7],
  [300, 10, 0, 78.9],
  [300, -10, 0, 79.3],
  [120, 5, 0, 86.0],
  [900, 0, 5, 26.7],
  [300, 0, 5, 50.8],
]) {
  const f = flown("Kerbin", 100, coast),
    c = aim(f, station(f, { raise, push }));
  say(c && Math.abs(c.cost - cost) < 0.1, `Kerbin 100 km, coast ${coast} s, ${raise} km, ${push} m/s: ${c && c.cost.toFixed(1)} instead of ${cost}`);
}
for (const sys of ["stock", "opm", "x25", "jnsq"]) {
  useSystem(sys);
  for (const b of NAMES)
    for (const h of [Math.min(hmax(b), Math.ceil(1.3 * O[b].min)), Math.round((hmin(b) + hmax(b)) / 2)])
      for (const coast of [Infinity, 300, 0]) {
        const f = flown(b, h, coast),
          at = `${sys} ${b} ${h} km, coast ${coast}`;
        for (const share of [0.2, 0.6, 1]) {
          const by = { push: share * pushMost(f) },
            g = follow(f, by, "new");
          say(g.how != "far", `${at}: a push of ${by.push.toFixed(1)} m/s stops it`);
          say(g.how != "slide" || (g.slide <= 30.01 && g.lead >= 300), `${at}: slides at ${g.slide} m/s in ${g.lead} s`);
          if (g.how == "aim") {
            say(g.aimed.cost <= reachMost(f), `${at}: aimed for ${g.aimed.cost} m/s`);
            const end = fly(f.mu, [g.aimed.p, g.aimed.v], -g.aimed.from)[0];
            say(len(add2(end, g.now[0], -1)) < 1, `${at}: the aimed ship misses the station`);
          }
          // what today's game takes, the rule takes too
          if (follow(f, by, "game").how != "far") say(g.how != "far", `${at}: today's game follows and the rule does not`);
        }
        const r = reachKm(f);
        say(r >= 0.99 * (gapOf(f, station(f, { push: pushMost(f) })) / 1e3), `${at}: reach ${r} km is less than what a push does`);
        // a pushed station that stops the route is farther off than the page says a ship can follow it
        const far = pushedKm(f);
        for (const v of [1.05, 1.5, 3].map((k) => k * pushMost(f)))
          if (follow(f, { push: v }, "new").how == "far") say(gapOf(f, station(f, { push: v })) / 1e3 > far - 1e-6, `${at}: ${v} m/s stops it within the ${far} km that are followed`);
        say(follow(f, { raise: 1.02 * r }, "new").how == "far" || r >= 49 * (f.rs / 1e3), `${at}: reach ${r} km is not where it ends`);
      }
}
console.log(`${n} checks, bad ${bad}`);
process.exit(bad ? 1 : 0);
