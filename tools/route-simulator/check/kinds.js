// What a ship does at every moment (src/kinds.js), for every trip of "All trips" and every numbered example, Ideal and Today's game, as a route
// and as a loop. One rule stands behind the colours, the numbers and the words of both rows, so a coast must not be "circling" in one of them:
//   - the kinds follow each other without a gap and add up to the time of the flight; a burn is within the flight
//   - the engine is on for the climbs, landings and hops only, each no longer than burnTime (twice that when it is flown in so short a time that
//     nothing is left to coast)
//   - it circles only for whole laps: never on a part that is shorter than one
//   - a stop takes no longer than STOPS in the game's flights, the rest is a wait
//   - from the launch site straight to a station it coasts most of the way in both rows, and circles in neither
//   - the words of "How each trip is timed" do not tell of an older game where the game's own launches are shown
//   node check/kinds.js
require("./rules.js")();
const TRIPS = JSON.parse(require("fs").readFileSync(require("path").join(__dirname, "..", "src", "trips.json"), "utf8")),
  placeOf = (name, second) => {
    const [b, what] = name.split(" ");
    return name == "KSC" ? ksc() : what == "base" ? GD(b, ...TRIPS[name]) : OR(b, TRIPS[name][second ? 1 : 0]);
  };
let flights = 0,
  bad = 0;
const err = (...a) => (bad++, console.log("BAD", ...a));
function flight(name, r, end) {
  flights++;
  const { kinds, burns } = doing(r),
    wide = 2 + 1e-6 * (end - r.L);
  let at = r.L;
  for (const [k, a, b] of kinds) {
    if (!"ecosw".includes(k)) err(name, "an unknown kind", k);
    if (Math.abs(a - at) > wide || b < a) err(name, "a gap of", Math.round(a - at), "s before", k);
    at = b;
  }
  if (Math.abs(at - end) > wide) err(name, "ends", Math.round(end - at), "s too early");
  for (const [u] of burns) if (u < r.L - wide || u > end + wide) err(name, "a burn outside the flight");
  const s = sums(r),
    game = r.ph[0].game,
    // the longest that the engine can be on, and the laps that fit in the parts on which it goes round
    on = (p) => (game ? "ud".includes(p.game.kind) && p.game.b : p.k == "up" ? p.r.l.X.b : p.k == "down" ? p.r.l.Y.b : p.r.l.kind == "hop" && p.r.l.X.b),
    most = r.ph.reduce((m, p) => m + (on(p) ? Math.min(p.b - p.a, 2 * burnTime(on(p))) : 0), 0),
    round = r.ph.reduce((m, p) => {
      const lap = game ? (p.game.kind == "c" ? p.game.lap : 0) : p.k == "circ" ? p.r.Tp : p.k == "circ2" && !p.r.hold ? p.r.Tb : 0,
        t = p.b - p.a;
      return m + (game && ((p.game.kind == "w orbit" && addsLaps(p.game)) || moreLaps(p)) ? t : lap && t > 0.97 * lap ? t : 0);
    }, 0);
  if (s.e > most + wide) err(name, "the engine is on for", Math.round(s.e), "s, at most", Math.round(most));
  if (s.o > round + wide) err(name, "circles for", Math.round(s.o), "s, on parts of", Math.round(round));
  if (game && s.s > STOPS * r.ph.filter((p) => "lg".includes(p.game.kind)).length + wide) err(name, "a wait is called a stop");
  // a wait in the middle of a part goes round for whole laps, or is a small piece of one: its way tells which
  if (game)
    for (const { game: z } of r.ph)
      if (z.kind == "w orbit" && z.way && O[z.b].par) {
        const laps = Math.max(...curves(z).map((c) => Math.abs(c.w[c.w.length - 1] - c.w[2]))) / 1e3 / TAU;
        if (addsLaps(z) ? laps < 0.97 : laps > 0.5) err(name, "goes round", laps.toFixed(2), "times in a wait, called", addsLaps(z) ? "circling" : "coasting");
      }
  return s;
}
// the words about today's game: where its own launches are shown, none may tell of the older game that today.js estimates
function words(name, R) {
  for (const m of methods(R)) {
    const { old, st } = asPlayed(m);
    if (!old || /back at (its|their) recorded place|not timed\.$|Not worked out|older game|Shown as if/.test(old) || /than shown here|Not built\./.test(st)) err(name, "tells of an older game:", old, st);
    if (O[m.l.X.b].par == m.l.Y.b && /the moon is in place on arrival/.test(old)) err(name, "leaves the moon that it is told to meet");
  }
}
function rows(name, S, replay, played) {
  useReplay(replay);
  const R = build(S, false);
  if (!R) return;
  setEnds(R, S);
  if (replay == "route") words(name, R);
  const Q = runsNew(R, 4),
    G = played(R.P);
  const what = `${name}, ${replay}`;
  Q.forEach((r, i) => flight(`${what}, Ideal ${i + 1}`, r, r.end));
  if (G && !G.no) G.Q.forEach((r, i) => flight(`${what}, Today ${i + 1}`, r, r.ph[r.ph.length - 1].b));
  return Q.length && G && !G.no ? [Q[0], G.Q[0]].map(sums) : null;
}
for (const [name, stops, system = STOCK] of EXR) {
  if (!stops) continue;
  useSystem(system);
  for (const replay of ["route", "loop"]) rows(name, stops(), replay, (P) => gameOf(name, replay, P));
}
useSystem(STOCK);
for (const key of Object.keys(TRIPS).filter((k) => k.includes(" > "))) {
  const [trip, replay] = key.split(" | "),
    [a, z] = trip.split(" > "),
    g = TRIPS[key];
  if (g.none) continue;
  const both = rows(trip, [placeOf(a), placeOf(z, a == z)], replay, (P) => gameOf(key, replay, P, g, g.way || []));
  // straight from the launch site to the station: the trip whose coast was once drawn as circling in one row and as flying in the other
  if (trip == "KSC > Kerbin station") {
    if (!both) err(key, "is not there");
    else
      both.forEach((s, i) => {
        if (s.o || s.w || s.c < 5 * s.e) err(key, ["Ideal", "Today"][i], "does not coast most of the way", JSON.stringify(s));
      });
  }
}
console.log("flights", flights, "bad", bad);
process.exit(bad ? 1 : 0);
