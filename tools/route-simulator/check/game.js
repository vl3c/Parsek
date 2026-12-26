// "Today's game" of the numbered examples and of "All trips": is every way of src/game.json and src/trips.json one that a ship can fly on the page? Each part begins where the one
// before ends, a dock is at its place, and what is not so is told (a miss, a corner or a jump at the edge of a body's space, a jump of an
// example in JUMPS).
// The launches themselves are checked by SimulatorGameTests and SimulatorTripsTests in Source/Parsek.Tests, which write the files.
//   node check/game.js
require("./rules.js")();
const abs = (b, p, u) => {
    let s = p;
    for (let k = b; O[k].par; k = O[k].par) s = truly(k, u).map((x, i) => x + s[i]);
    return s;
  },
  off = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1]);
// The examples whose ship jumps round one body, a fault of the game that the page tells: into the low orbit on the way to a station
// round the Sun, a landing on Eeloo, a dock and a landing on the trip to Nissee, the way down of a loop that docks at a depot at home.
const JUMPS = [49, 61, 67];
let ways = 0,
  bad = 0;
const err = (...a) => (bad++, console.log("BAD", ...a));
let n = 0;
const say = ({ game: z }) => `${z.kind} ${z.b}`;
// Does Play get over a part on which the ship is out of sight for a while, sixty pictures a second and a minute at most?
function plays(p) {
  const at = (u) => onGame(p, u);
  let u = p.a + 1e-3 * (p.b - p.a);
  for (let i = 0; i < 3600 && u < p.b; i++) u = pace({ a: p.a, b: p.b, at, m: farOut(p), lap: 0, keep: 0.25, least: 0, z: at(u) ? 0 : 2.2 }, u, 1 / 60);
  return u >= p.b;
}
// The launches and the ways of one setup, as a route and as a loop
function all(n, P, played) {
  for (const replay of ["route", "loop"]) {
    const G = played(replay);
    if (!G || G.no) continue;
    if (G.stops.some((s) => !s.no)) err(n, replay, "a stop is no place of the example");
    G.Q.forEach((r, i) => {
      if (!(r.L >= G.T0 - 1 && r.got > r.L && (!i || r.L > G.Q[i - 1].L))) err(n, replay, "launch", i + 1, "at a wrong time");
      if (!r.drawn) return;
      ways++;
      let before = null,
        gone = false;
      for (const p of r.ph) {
        const z = p.game,
          a = onGame(p, p.a),
          b = onGame(p, p.b);
        gone = gone || !!z.hidden;
        if (z.hidden && !plays(p)) err(n, replay, "launch", i + 1, "Play does not come to the end of:", say(p));
        if (!a && gone) before = null; // the page tells that the game shows no ship from here on
        else if (!a) err(n, replay, "launch", i + 1, "no way for a part:", say(p));
        else {
          // no ship goes round faster than on a circle at its lowest point
          const low = Math.max(O[z.b].R, 1e3 * Math.min(...z.way.filter((h, j) => j % 3 == 1 && h > 0))),
            turns = Math.max(...curves(z).map((c) => Math.abs(c.w[c.w.length - 1] - c.w[2]))) / 1e3 / TAU;
          if (turns > 1.5 + (p.b - p.a) / (TAU * Math.sqrt(low ** 3 / O[z.b].mu))) err(n, replay, "launch", i + 1, "goes round", turns.toFixed(1), "times:", say(p));
          // the way holds four digits, seen from the Sun a part ends that far off
          const at = abs(z.b, a, p.a),
            told = before && ((z.jump && JUMPS.includes(n)) || z.corner || before.z.corner || z.kind[0] == "w" || before.z.kind[0] == "w");
          if (before && !told && off(at, before.at) > 0.03 * Math.min(Math.hypot(...a), Math.hypot(...before.b)) + 1e-3 * Math.max(Math.hypot(...a), Math.hypot(...before.b)) + 2e4)
            err(n, replay, "launch", i + 1, "jumps", Math.round(off(at, before.at) / 1e3), "km to:", say(p));
          before = b && { at: abs(z.b, b, p.b), b, z };
        }
        if (z.kind == "l" && a) {
          const s = z.at,
            r = s.r * (s.g ? Math.cos(s.lat * RAD) : 1),
            d = off(a, pol(r, s.th + s.w * p.a));
          if (s.b != z.b) err(n, replay, "launch", i + 1, "is docked round", z.b, "at a stop round", s.b);
          else if (d > 0.02 * s.r + 1e3 && !z.miss) err(n, replay, "launch", i + 1, "is docked", Math.round(d / 1e3), "km from", say(p));
        }
      }
    });
  }
}
for (const [name, stops, system = STOCK] of EXR) {
  if (!stops) continue;
  n++;
  useSystem(system);
  const P = stops().map((s, i) => ({ ...s, o: { no: i + 1 } }));
  all(n, P, (replay) => gameOf(name, replay, P));
}
// the trips of "All trips", src/trips.json
useSystem(STOCK);
const TRIPS = JSON.parse(require("fs").readFileSync(require("path").join(__dirname, "..", "src", "trips.json"), "utf8")),
  placeOf = (name, second) => {
    const [b, what] = name.split(" ");
    return name == "KSC" ? ksc() : what == "base" ? GD(b, ...TRIPS[name]) : OR(b, TRIPS[name][second ? 1 : 0]);
  };
for (const key of new Set(Object.keys(TRIPS).filter((k) => k.includes(">")).map((k) => k.split(" | ")[0]))) {
  const [a, z] = key.split(" > "),
    P = [placeOf(a), placeOf(z, a == z)].map((s, i) => ({ ...s, o: { no: i + 1 } }));
  all(key, P, (replay) => {
    const g = TRIPS[`${key} | ${replay}`];
    return !g || g.none ? null : gameOf(key, replay, P, g, g.way || []);
  });
}
console.log("ways", ways, "bad", bad);
process.exit(bad ? 1 : 0);
