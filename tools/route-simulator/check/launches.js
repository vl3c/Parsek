// The Ideal launches of every numbered example as JSON, to compare them with the launches of the game or of another program.
//   node check/launches.js [stock|opm] [route|loop]
// The examples are missions of the stock planets; with opm the same ones are flown among the planets of Outer Planets Mod.
// For each example: every place in the order of the flight, and the first 6 ships. All times in seconds from the start of the game's clock.
// start: the ship leaves its first place. For every trip: leaves, launch (the path to the next place begins), arrives (it ends), docks.
require("./rules.js")();
const [, , system = "stock", replay = "route"] = process.argv;
if (!SYSTEMS[system] || !["route", "loop"].includes(replay)) {
  console.error("node check/launches.js [stock|opm] [route|loop]");
  process.exit(2);
}
useSystem(system);
useReplay(replay);
const s = (t) => Math.round(t * 10) / 10,
  stop = ({ b, g, h, lat, lon, own, past, tour }) => ({
    body: b,
    ...(g ? { ground: true, lat, lon } : { height: h }),
    ...(own ? { own: true } : {}),
    ...(past ? { past } : {}),
    ...(tour ? { tour } : {}),
  }),
  name = (p) => (typeof p == "string" ? p : `stop ${p.no}`);
const out = EXR.filter((e) => e[1]).map(([title, stops], i) => {
  const S = stops(),
    R = build(S, false);
  setEnds(R, S);
  const Q = runsNew(R, 6),
    w = reason(R, Q);
  R.P.forEach((p, k) => (p.no = k + 1));
  return {
    no: i + 1,
    name: title,
    stops: S.map(stop),
    bodies: [...new Set(R.legs.flatMap((l) => (l.tour ? l.tour.q : [l.X.b, l.past, l.Y.b]).filter(Boolean)))],
    linesUp: { between: w.between.map(name), every: s(w.beat), use: w.every, longer: w.longer },
    ships: Q.map((r) => ({
      start: s(r.L),
      end: s(r.end),
      trips: r.o.map((z) => ({ from: z.l.X.b, to: z.l.Y.b, leaves: s(z.L), launch: s(z.G), arrives: s(z.E), docks: s(z.dock), fuel: s(z.x) })),
    })),
  };
});
console.log(JSON.stringify({ system, replay, examples: out }, null, 1));
