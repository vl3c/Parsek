// ---- how each trip of a route is timed: the situation it is and the ideal rule, in the words and under the names of
// docs/dev/route-and-loop-rules.md. Change both together. What is not decided there says "proposed". Today's rule: today.js.
const HOW = {
  "ground-to-station":
    "Launches when the station passes over the launch site. Launch, climb and coast to the station as recorded. Laps that your flight waited in a low orbit are left out.",
  "station-to-station":
    "Circles beside the real station until the next one is in place, with up to 2% extra fuel. Or waits docked and turns the flown path to where the two stations are then, when that docks first (proposed).",
  "next-station":
    "Waits docked until the next station is in place and turns the flown path to it. Or circles, with up to 2% extra fuel, when that docks first.",
  "orbit-to-landing":
    "Leaves when the ship and the landing place are the right distance apart. The path is turned with the ground.",
  "planet-to-own-moon":
    "Turns the whole path to where the moon is now.",
  "planet-to-tilted-moon":
    "Launches at once. Changes its plane on the way to the moon, and circles there until the station or the base is in place.",
  "moon-to-moon":
    "A new path each time both moons are in position, as between planets. Circles until the stations are in place.",
  "planet-to-planet":
    "A new path for every launch window. Circles at the target until the place there fits, with up to 2% extra fuel.",
  "station-to-planet":
    "Leaves the real station: circles beside it until the window opens, with up to 2% extra fuel.",
  "moon-to-planet":
    "A new path for every launch window, the cheapest one with the moon in place. Circles until the stations are in place.",
  "planet-to-far-moon":
    "A new path for every launch window, the cheapest one with the moon in place. Circles until the stations are in place.",
  "ground-to-ground":
    "Leaves at once, as recorded.",
  // the cases that had no rule until the coverage check of 12-23
  "moon-to-far-moon":
    "Leaves when the first moon is back in place, on a new path aimed so that the second moon is in place on arrival. Circles until the stations are in place.",
  "to-sun-orbit":
    "The station is timed like a planet: a new path for every launch window.",
  "own-ship":
    "The two ships of the mission stay together as recorded. Laps are added or left out for both at once.",
  "past-a-far-moon":
    "Launches when the planet and the moon it passes are both in place. The path near the moon keeps its shape, then the ship circles until the station is in place.",
  "fits-no-rule":
    "Keeps every pass as recorded and aims new arcs between them. Flies every launch with corners of at most 10 degrees and speeds within 1,000 m/s, or the best one of 20 years.",
  "moons-of-jool":
    "Arrives when the three moons are in place, which is every 9.8 days, so the pass is flown as recorded. Takes the windows that arrive from nearly the same side.",
};
// the same for a looped mission, where it differs: nothing circles beside a station
const LOOP = {
  "station-to-station":
    "Waits docked until the two stations stand as in the flight. The flown path is turned to where they are then.",
  "next-station":
    "Waits docked until the next station is in place. The flown path is turned to it.",
  "planet-to-own-moon":
    "Turns the whole path to where the moon is now. Flies it up to 5% faster or slower, so that both ends are in place (proposed).",
  "planet-to-tilted-moon":
    "Leaves when the station or the base will be in place on arrival. Changes its plane on the way to the moon.",
  "moon-to-moon":
    "A new path each time both moons are in position, as between planets, aimed so that the stations are in place too.",
  "planet-to-planet":
    "A new path for every launch window, aimed so that a station at the target is in place on arrival.",
  "station-to-planet":
    "Leaves the real station: waits docked until it stands right for the launch window. The path is aimed so that both ends are in place.",
  "moon-to-planet":
    "A new path for every launch window, the cheapest one with the moon and the stations in place.",
  "planet-to-far-moon":
    "A new path for every launch window, the cheapest one with the moon and the stations in place.",
  "moon-to-far-moon":
    "Leaves when the first moon is back in place, on a new path aimed so that the second moon and the stations are in place on arrival.",
  "past-a-far-moon":
    "Launches when the planet and the moon it passes are both in place, at the moment from which the way down ends at the station.",
};
// the same for a way straight down to the ground, for routes and loops
const PASS_DOWN =
  "Launches when the planet and the moon it passes are both in place, at the moment from which the way down ends on the landing place. The path near the moon keeps its shape, turned as a whole, and the ship does not circle before it lands.";
const TILTED = {
  back: "Leaves when the station and the moon stand as in the flight. The whole path is turned to where the moon is now, with a change of plane on the way.",
};
function situation(l, i) {
  const { X, Y, c } = l;
  if (l.kind == "hop") return "ground-to-ground";
  if (X.own || Y.own) return "own-ship";
  if (l.past) return "past-a-far-moon";
  if (l.tour) return l.tour.M ? "moons-of-jool" : "fits-no-rule";
  if (c && c.k2 == DOT) return "to-sun-orbit";
  if (l.kind == "same")
    return X.g ? "ground-to-station" : Y.g ? "orbit-to-landing" : i ? "next-station" : "station-to-station";
  if (!O[c.anc].par)
    return c.m1 && c.m2 ? "moon-to-far-moon" : c.m1 ? "moon-to-planet" : c.m2 ? "planet-to-far-moon" : X.g ? "planet-to-planet" : "station-to-planet";
  if (c.turn) return "moon-to-moon";
  return tilt(l) ? "planet-to-tilted-moon" : "planet-to-own-moon";
}
// what a loiter orbit switch of a stop changes on the trip there or the trip on
const SWITCHED = {
  dep: [" Flown without a loiter orbit before leaving: leaves straight from its start when that is in the right place.", " Flown with a loiter orbit before leaving: sets off at once and circles until it can leave, for any part of a lap."],
  arr: [" Flown without a loiter orbit on arrival: goes straight to its target, on a path aimed so that the target is in place.", " Flown with a loiter orbit on arrival: circles its target first."],
  // straight from the ground of a planet to another one, or straight down to it
  out: () => ` Where that costs more than ${nf(AIM())} m/s, the recorded way out is turned with the launch site instead, with a corner of at most 90 degrees at the edge of its planet's space.`,
  bend: () => ` Where that costs more than ${nf(AIM())} m/s, the recorded way in is turned to the landing place, with a corner at the edge of its planet's space.`,
  via: " Flown by a low orbit round the planet: circles there until the moon is in place.",
};
const switched = (l) =>
  ["dep", "arr"]
    .map((k) => {
      if (on(l, k) == ends(l)[k][0]) return "";
      const s = k == "dep" ? l.X : l.Y;
      return SWITCHED[k][+on(l, k)] + (!on(l, k) && s.g && l.c.turn ? SWITCHED[k == "dep" ? "out" : "bend"]() : "");
    })
    .join("") + (l.via ? SWITCHED.via : "");
// what holds for more than one situation
function besides(R, l, i) {
  const { c } = l;
  return [
    l.kind == "cross" && c.turn && tilt(l) ? " The change of plane between the two moons is flown on the way and counted as fuel." : "",
    l.kind == "cross" && !l.tour && c.P > RARE() ? ` Its launch window comes every ${Math.round(c.P / HY)} years${larger() ? " of Kerbin" : ""}. A ship that would wait for it longer than 30 years takes the cheapest path of those 30.` : "",
    !i && R.legs.some((q) => q.kind != "hop") && (R.legs.length > 1 || l.kind == "cross") ? " The start moves later as long as the delivery stays the same (proposed)." : "",
    !i && loops() && R.legs.some((q) => (!q.X.g && !q.X.own) || (!q.Y.g && !q.Y.own)) ? " When a station was moved or is gone, the loop goes on with a ghost of it and does not wait for it (not shown here)." : "",
    !i && R.nth > 1 ? ` At most ${MOST} ships are under way at the same time, so only every ${R.nth == 2 ? "second" : R.nth == 3 ? "third" : R.nth + "th"} launch is used.` : "",
  ].join("");
}
function methods(R) {
  return R.legs.map((l, i) => {
    const id = situation(l, i);
    return {
      l,
      id,
      plan: (own(l) && tilt(l) && l.c.k1 ? TILTED.back : id == "past-a-far-moon" && l.Y.g ? PASS_DOWN : (loops() && LOOP[id]) || HOW[id]) + switched(l) + besides(R, l, i),
      ...game(R, l, i, id),
    };
  });
}
