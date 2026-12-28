// The numbered examples of the stock planets once more among larger ones: check/examples.js flies each of them with its own planets only.
//   - every example whose places exist there has launches, as a supply route and as a looped mission
//   - a way past a moon straight down to the ground never circles before it lands, on any planets, and a route flies it as a loop does
//   - the way in is turned to the moon and the ground by at most 90 degrees there (the corner at the edge of the planet's space)
//   node check/larger.js   (about a second)
require("./rules.js")();
const RUNS = 4,
  fly = (stops, replay) => {
    useReplay(replay);
    const S = stops(),
      R = build(S, false);
    setEnds(R, S);
    return runsNew(R, RUNS);
  };
let flights = 0,
  bad = 0;
const err = (...a) => (bad++, console.log("BAD", ...a)),
  // stock's Ike goes with Duna's ground, so example 74 cannot show there what a moon at its own pace does
  list = [...EXR.filter((e) => e[1] && !e[2]), ["KSC past Gilly straight to Eve", () => [ksc(), { ...GD("Eve", 0, 0), arr: false, past: "Gilly" }]]];
for (const system of ["stock", "x25", "jnsq"]) {
  useSystem(system);
  for (const [name, stops] of list) {
    if (stops().some((s) => !O[s.b] || (s.past && !O[s.past]) || (s.tour && larger()))) continue;
    const [route, loop] = ["route", "loop"].map((v) => fly(stops, v));
    flights += 2;
    if (route.length < RUNS || loop.length < RUNS) err(system, name, "has launches", route.length, loop.length);
    if (!stops().some((s) => s.past && s.g)) continue;
    for (const r of [...route, ...loop]) if (r.ph.some((p) => p.k == "circ2")) err(system, name, "circles before it lands", r.ph.map((p) => p.k).join(" "));
    for (const r of [...route, ...loop]) if (Math.abs(r.o[0].turned || 0) > 90) err(system, name, "comes in from the wrong side, degrees", Math.round(r.o[0].turned));
    route.forEach((r, i) => Math.abs(r.L - loop[i].L) + Math.abs(r.end - loop[i].end) > 1 && err(system, name, "a route flies it otherwise than a loop, ship", i + 1));
  }
}
console.log("flights", flights, "bad", bad);
process.exit(bad ? 1 : 0);
