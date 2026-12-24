// ---- how each trip of a route is timed: the situation it is, today's rule and the ideal one, in the words and under the
// names of docs/dev/route-and-loop-rules.md. Change both together.
const HOW = {
  "ground-to-station": {
    old: "Launches when the station passes over the launch site. The whole flight is turned, as recorded with its waiting laps.",
    plan: "Launches when the station passes over the launch site. Launch, climb and coast to the station as recorded, without the waiting laps.",
    st: "Built. Leaving out the waiting laps is not built.",
  },
  "station-to-station": {
    old: "Leaves the real station and circles until the next one is in place, with up to 2% extra fuel.",
    plan: "Leaves the real station and circles until the next one is in place, with up to 2% extra fuel.",
    st: "Built for the first two trips of a route round one body.",
  },
  "next-station": {
    old: "Waits docked, then circles until the next station is in place, with up to 2% extra fuel.",
    plan: "Waits docked, then circles until the next station is in place, with up to 2% extra fuel.",
    st: "Built for the first two trips of a route round one body.",
  },
  "orbit-to-landing": {
    old: "Waits until the station and the ground below are both back near their recorded places. Read from the code, not flown.",
    plan: "Leaves when the ship and the landing place are the right distance apart. The path is turned with the ground.",
    st: "Not built.",
  },
  "planet-to-own-moon": {
    old: "Waits until the moon is back at its recorded place.",
    plan: "Turns the whole path to where the moon is now.",
    st: "Not built.",
  },
  "planet-to-tilted-moon": {
    old: "Waits until the moon is back at its recorded place.",
    plan: "Launches at once. Changes its plane on the way to the moon, and circles there until the station or the base is in place.",
    st: "Not built.",
  },
  "moon-to-moon": {
    old: "Waits until both moons are back at their recorded places.",
    plan: "A new path each time both moons are in position, as between planets. Circles until the stations are in place.",
    st: "Not built.",
  },
  "planet-to-planet": {
    old: "A new path for every launch window, rounded to whole days of the launch site. Waits far out from the target until the place there fits.",
    plan: "A new path for every launch window. Circles at the target until the place there fits, with up to 2% extra fuel.",
    st: "Not built.",
  },
  "station-to-planet": {
    old: "A new path for every launch window. Waits far out from the target until the place there fits.",
    plan: "Leaves the real station: circles beside it until the window opens, with up to 2% extra fuel.",
    st: "Not built.",
  },
  "moon-to-planet": {
    old: "A new path for every launch window. The place of the moon it leaves is not timed.",
    plan: "A new path for every launch window, the cheapest one with the moon in place. Circles until the stations are in place.",
    st: "Not built.",
  },
  "planet-to-far-moon": {
    old: "A new path for every launch window, aimed at the planet. Waits far out until the moon is back at its recorded place. A station round that moon is not timed.",
    plan: "A new path for every launch window, the cheapest one with the moon in place. Circles until the stations are in place.",
    st: "Not built.",
  },
  "ground-to-ground": {
    old: "Leaves at once, as recorded.",
    plan: "Leaves at once, as recorded.",
    st: "Built.",
  },
};
// The four cases that had no rule until the coverage check of 12-23.
Object.assign(HOW, {
  "moon-to-far-moon": {
    old: "A new path for every launch window, aimed at the planet. The moon it leaves is not timed. Waits far out until the other moon is back at its recorded place.",
    plan: "Leaves when the first moon is back in place, on a new path aimed so that the second moon is in place on arrival. Circles until the stations are in place.",
    st: "Not built.",
  },
  "to-sun-orbit": {
    old: "Not worked out.",
    plan: "The station is timed like a planet: a new path for every launch window.",
    st: "Not built.",
  },
  "own-ship": {
    old: "Not worked out.",
    plan: "The two ships of the mission stay together as recorded. Laps are added or left out for both at once.",
    st: "Not built.",
  },
  "past-a-far-moon": {
    old: "Not worked out.",
    plan: "Launches when the planet and the moon it passes are both in place. The path near the moon keeps its shape, then the ship circles until the station is in place.",
    st: "Not built. The picture shows the path past the moon in a simple form.",
  },
  "fits-no-rule": {
    old: "Not aimed: flown as recorded, again and again, with the planets where they happen to be. The ship jumps from one path to the next.",
    plan: "Keeps every pass as recorded and aims new arcs between them. Flies every launch with corners of at most 10 degrees and speeds within 1,000 m/s, or the best one of 20 years.",
    st: "Not built.",
  },
  "moons-of-jool": {
    old: "Waits far out from Jool, at most 9.8 days, until the three moons are in place, then flies the recorded path.",
    plan: "Arrives when the three moons are in place, which is every 9.8 days, so the pass is flown as recorded. Takes the windows that arrive from nearly the same side.",
    st: "Built, except the choice of the windows and the arrival without a wait. That choice is a proposal.",
  },
});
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
// Today's game times only a part of a route: the trip to the first other body, else the first station, or the first two trips
// between stations. The rest is flown as recorded. This says for one trip what runsOld does.
function today(R, l, i, text) {
  const l0 = R.legs[0],
    X = l0.X,
    F = R.legs[R.cr],
    both = (l) => l.kind == "same" && !l.X.g && !l.Y.g,
    none = "As recorded, not timed.",
    // a route from the ground that is not turned (oldTurned) keeps its launch windows
    windows = "Waits for a day when the station is back at its recorded place. May add up to 10 laps in a low orbit.",
    // on a trip to a moon the launch waits for the first station and for every ground elsewhere too (fits in runsOld)
    st1 = R.P.find((s, j) => j && !s.g && s.o != X.o),
    fits = (p) => F.c.anc != "Sun" && (p.g ? !(X.g && p.b == X.b) : p === st1 && !(p.b == X.b && !X.g));
  if (l.kind == "hop")
    return i || R.legs.every((z) => z.kind == "hop") ? text : "As recorded. The launch waits for a later trip.";
  if (F) {
    if (l === F)
      return l.X.g || l.c.m1 || R.P.some((p) => p.o == l.X.o && fits(p)) ? text : text + " The station it leaves is not timed.";
    return fits(l.Y) ? `The launch also waits until ${l.Y.g ? "this ground" : "this station"} is back at its recorded place.` : none;
  }
  if (both(l0)) return i < 2 && both(l) ? text : none;
  if (i && oldTurned(R)) return "Turned with the launch, so it ends at its recorded place.";
  const ti = R.P.findIndex((s, j) => j && !s.g && s.o != X.o && s.b == X.b);
  if (ti < 0) return !X.g && l.Y.g ? (i ? "The launch also waits for this ground." : text) : none;
  if (i < ti - 1) return `As recorded. The launch waits until ${ti < 9 ? "stop " + R.P[ti].o.no : "a later stop"} is in place.`;
  if (i == ti - 1)
    return X.g ? (oldTurned(R) ? text : windows) : "Leaves after whole laps of the first station, and adds laps until this station is in place.";
  if (X.g && !l.X.g && l.Y.g && l.Y.b == X.b)
    return "As recorded. After added or left out laps it first circles until its place is under it: less than a lap in a level orbit.";
  return i == ti && both(l) && !X.g ? "Waits docked, then adds laps until the next station is in place." : none;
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
      ...HOW[id],
      ...(tilt(l) && l.c.k1 ? { plan: TILTED.back } : {}),
      old: HOW[id].old == "Not worked out." || l.tour ? HOW[id].old : today(R, l, i, HOW[id].old),
      ...(id == "ground-to-station" && !oldTurned(R)
        ? { st: "Built only for a route with one station that stays round this body. Leaving out the waiting laps is not built." }
        : {}),
    };
  }).map((m) => ({ ...m, plan: m.plan + switched(m.l) }));
}
