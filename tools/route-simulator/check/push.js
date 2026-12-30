// node check/push.js: the tab "Pushed station". Exit code 1 when something is wrong.
require("./rules.js")("push.js", "push-pictures.js");
let bad = 0,
  n = 0;
const say = (ok, what) => (n++, ok || (bad++, console.log("wrong:", what)));
require("vm").runInThisContext("globalThis.P = { flown, station, aim, follow, reachKm, pushedKm, gapOf, pushMost, reachMost, fly, len, add2, O, NAMES, hmin, hmax, useSystem, sights, smooth, TAU, NOW_PUSH }");
const { flown, station, aim, follow, reachKm, pushedKm, gapOf, pushMost, reachMost, fly, len, add2, O, NAMES, hmin, hmax, useSystem, sights, TAU } = globalThis.P;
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
// Both pictures show the same flight: at every moment each of them has the station, the ship and the recorded place in the same direction from the
// middle of the planet and in the same order of height, all of them fly counterclockwise in both, and the dock is at the top.
const MID = { map: [280, 262] },
  turned = (a, b) => {
    const d = (b - a) % TAU;
    return d > Math.PI ? d - TAU : d < -Math.PI ? d + TAU : d;
  };
let drawn = 0;
for (const sys of ["stock"]) {
  useSystem(sys);
  for (const b of NAMES)
    for (const h of [Math.min(hmax(b), Math.ceil(1.3 * O[b].min)), Math.round((hmin(b) + hmax(b)) / 2)])
      for (const coast of [Infinity, 300, 120, 0])
        for (const by of [{ push: 1 }, { push: Math.min(5, 0.35 * flown(b, h, 0).vs) }, { raise: 5 }, { raise: 100 }, { raise: -Math.min(10, h - hmin(b)) }])
          for (const loop of [false, true])
            for (const mode of ["new", "game"]) {
              const f = flown(b, h, coast),
                g = follow(f, by, mode),
                T = coast ? f.way : f.half,
                from = -Math.min(f.half, g.how == "slide" ? Math.max(T, g.lead) : T),
                v = sights(f, g, loop, from, Math.min(600, 0.15 * f.half)),
                at = `${sys} ${b} ${h} km, coast ${coast}, ${JSON.stringify(by)}, ${loop ? "loop" : "route"}, ${mode}`,
                centre = { map: MID.map, near: v.middle },
                angle = (pic, xy) => Math.atan2(centre[pic][0] - xy[0], centre[pic][1] - xy[1]), // 0 at the top, more is counterclockwise
                wrong = new Set(),
                last = {};
              drawn++;
              for (let i = 0; i <= 30; i++) {
                const s = -Math.min(v.back, -from) + ((v.after + Math.min(v.back, -from)) * i) / 30,
                  p = v.places(s),
                  high = {};
                for (const w of ["then", "now", "ship"]) {
                  if (!p[w]) continue;
                  const pics = { map: v.map(p[w][0]), near: v.near(p[w][0]) };
                  if (!pics.near) {
                    wrong.add(`${w} is missing near the dock`);
                    continue;
                  }
                  const a = angle("map", pics.map),
                    c = angle("near", pics.near);
                  if (Math.abs(turned(a, c)) > 1e-6) wrong.add(`${w} stands elsewhere in the two pictures`);
                  for (const pic of ["map", "near"]) {
                    const xy = pics[pic],
                      was = last[w + pic];
                    if (was && !(turned(angle(pic, was), angle(pic, xy)) > 0)) wrong.add(`${w} does not fly counterclockwise in ${pic}`);
                    if (pic == "near" && v.larger > 1.01 && was && !(xy[0] < was[0])) wrong.add(`${w} goes to the right near the dock`);
                    last[w + pic] = xy;
                    (high[pic] = high[pic] || {})[w] = Math.hypot(xy[0] - centre[pic][0], xy[1] - centre[pic][1]);
                  }
                  if (!(pics.near[0] > 20 && pics.near[0] < 700 && pics.near[1] > 30 && pics.near[1] < 520)) wrong.add(`${w} leaves the second picture`);
                }
                for (const [w, u] of [["now", "then"], ["ship", "now"], ["ship", "then"]])
                  if (high.map && w in high.map && u in high.map && (high.map[w] - high.map[u]) * (high.near[w] - high.near[u]) < -1e-6) wrong.add(`${w} and ${u} change places`);
              }
              const d = v.places(0);
              if (Math.abs(angle("near", v.near(d.now[0]))) > 1e-6) wrong.add("the dock is not at the top");
              if (g.how != "far" && Math.hypot(...[0, 1].map((k) => v.near(d.ship[0])[k] - v.near(d.now[0])[k])) > 1.5) wrong.add("the ship is not at the station at the dock");
              say(!wrong.size, `${at}: ${[...wrong].join(", ")}`);
            }
}
console.log(`${drawn} flights drawn in both pictures`);
console.log(`${n} checks, bad ${bad}`);
process.exit(bad ? 1 : 0);
