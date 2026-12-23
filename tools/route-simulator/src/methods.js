// ---- how each trip of a route is timed: the situation it is, today's rule and the optimized one, in the words and under the
// names of docs/dev/route-and-loop-rules.md. Change both together.
const HOW = {
  "ground-to-station": {
    old: "Waits for a day when the station is back at its recorded place. May add up to 10 laps in a low orbit.",
    plan: "Launches when the station passes over the launch site. Launch and climb as recorded, then straight up to the station.",
    st: "Being built. The straight way up is not built.",
  },
  "station-to-station": {
    old: "Leaves the real station and circles until the next one is in place, with up to 2% extra fuel.",
    plan: "The same.",
    st: "Built.",
  },
  "next-station": {
    old: "Waits docked, then circles until the next station is in place.",
    plan: "The same, also for every stop after it.",
    st: "Built for the first two trips.",
  },
  "orbit-to-landing": {
    old: "Waits until the station and the ground below are both back near their recorded places. Read from the code, not flown.",
    plan: "Leaves when the ship and the landing place are the right distance apart. The path is turned with the ground.",
    st: "Not built.",
  },
  "planet-to-own-moon": {
    old: "Waits until the moon is back at its recorded place. The station it leaves is not timed.",
    plan: "Turns the whole path to where the moon is now.",
    st: "Not built.",
  },
  "planet-to-tilted-moon": {
    old: "Waits until the moon is back at its recorded place. The station it leaves is not timed.",
    plan: "Waits for the moon too, and circles until the stations are in place, with up to 2% extra fuel.",
    st: "Not decided: this moon's orbit is tilted or stretched.",
  },
  "moon-to-moon": {
    old: "Waits until both moons are back at their recorded places.",
    plan: "Turns the whole path when both moons stand to each other as in the flight. Circles until the stations are in place.",
    st: "Not decided.",
  },
  "planet-to-planet": {
    old: "A new path for every launch window, rounded to whole Kerbin days. Waits far out from the target until the place there fits.",
    plan: "A new path for every launch window. Circles at the target until the place there fits, with up to 2% extra fuel.",
    st: "Not built.",
  },
  "station-to-planet": {
    old: "A new path for every launch window. The station it leaves is not timed.",
    plan: "Leaves the real station: circles beside it until the window opens, with up to 2% extra fuel.",
    st: "Not decided. The other idea: leave up to one lap early and wait far out from the planet, with no extra fuel.",
  },
  "ground-to-ground": {
    old: "Leaves at once, as recorded.",
    plan: "The same.",
    st: "Built.",
  },
};
function situation(l, i) {
  const { X, Y, c } = l;
  if (l.kind == "hop") return "ground-to-ground";
  if (l.kind == "same")
    return X.g ? "ground-to-station" : Y.g ? "orbit-to-landing" : i ? "next-station" : "station-to-station";
  if (c.anc == "Sun") return X.g ? "planet-to-planet" : "station-to-planet";
  if (c.turn) return "moon-to-moon";
  return EVEN[c.k1 || c.k2] ? "planet-to-own-moon" : "planet-to-tilted-moon";
}
// today's game times only a part of a route: the trip to the first other body, else the first station, or the first two trips
// between stations. The rest is flown as recorded.
function methods(R) {
  const X = R.legs[0].X,
    ti = R.P.findIndex((s, i) => i && !s.g && s.o != X.o && s.b == X.b),
    both = (l) => l.kind == "same" && !l.X.g && !l.Y.g,
    F = R.legs[R.cr],
    st1 = R.P.find((s, i) => i && !s.g && s.o != X.o),
    // on a trip to a moon the launch also waits for the first station and for every other ground (runsOld, fits)
    also = (Y) => F && F.c.anc != "Sun" && (Y.g ? !(X.g && Y.b == X.b) : Y === st1 && !(Y.b == X.b && !X.g));
  return R.legs.map((l, i) => {
    const id = situation(l, i),
      timed =
        l.kind == "hop" ||
        (R.cr >= 0 ? i == R.cr : both(R.legs[0]) ? i < 2 && both(l) : ti > 0 ? i == ti - 1 || (i == ti && both(l) && !X.g) : !i);
    return { l, id, ...HOW[id], ...(timed
        ? {}
        : {
            old: also(l.Y)
              ? `The launch also waits until ${l.Y.g ? "this ground" : "this station"} is back at its recorded place.`
              : "As recorded, not timed.",
          }) };
  });
}
