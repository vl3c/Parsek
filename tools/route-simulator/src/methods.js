// ---- how each trip of a route is timed: the situation it is and the ideal rule, in the words and under the names of
// docs/dev/route-and-loop-rules.md. Change both together. Today's rule: today.js.
const HOW = {
  "ground-to-station":
    "Launches when the station passes over the launch site. Launch, climb and coast to the station as recorded, without the waiting laps.",
  "station-to-station":
    "Leaves the real station and circles until the next one is in place, with up to 2% extra fuel.",
  "next-station":
    "Waits docked, then circles until the next station is in place, with up to 2% extra fuel.",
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
  if (c.anc == "Sun")
    return c.m1 && c.m2 ? "moon-to-far-moon" : c.m1 ? "moon-to-planet" : c.m2 ? "planet-to-far-moon" : X.g ? "planet-to-planet" : "station-to-planet";
  if (c.turn) return "moon-to-moon";
  return EVEN[c.k1 || c.k2] ? "planet-to-own-moon" : "planet-to-tilted-moon";
}
// what a loiter orbit switch of a stop changes on the trip there or the trip on
const SWITCHED = {
  dep: [" Flown without a loiter orbit before leaving: leaves straight from its start when that is in the right place.", " Flown with a loiter orbit before leaving: sets off at once and circles until it can leave."],
  arr: [" Flown without a loiter orbit on arrival: goes straight to its target, on a path aimed so that the target is in place.", " Flown with a loiter orbit on arrival: circles its target first."],
  via: " Flown by a low orbit round the planet: circles there until the moon is in place.",
};
const switched = (l) =>
  ["dep", "arr"].map((k) => (on(l, k) != ends(l)[k][0] ? SWITCHED[k][+on(l, k)] : "")).join("") + (l.via ? SWITCHED.via : "");
function methods(R) {
  return R.legs.map((l, i) => {
    const id = situation(l, i);
    return {
      l,
      id,
      plan: (tilt(l) && l.c.k1 ? TILTED.back : HOW[id]) + switched(l),
      ...game(R, l, i, id),
    };
  });
}
