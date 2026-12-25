// ---- "Today's game" of the numbered examples: not worked out here but read from PLAYED (game.json), what the game's own scheduler and
// replay do with a test flight of each example, as a supply route and as a looped mission. SimulatorGameTests in Source/Parsek.Tests
// writes it and fails when the game does something else. What each number is: SimulatorGame.Write there. For a route of one's own the
// page can only estimate (today.js).
// What is known to be wrong in the game today, said under the examples that show it: [examples, "route", "loop" or "" for both, the text].
// Take a line out with the PR that corrects the game.
const FAULTS = [
  [["Mun station to Mun base"], "", "Known fault of the game: it waits until the station, the base and the Mun all stand exactly as in your flight. The path is not turned to where they are."],
  [
    ["Kerbin station to a higher station", "Kerbin station to a lower station", "Three Kerbin stations"],
    "loop",
    "Known fault of the game: a loop between stations round one body is not turned, so it waits until all of them are back at their recorded places.",
  ],
  [
    ["Moho base straight to Kerbin station"],
    "",
    "Known fault of the game: it takes the base for a station and launches after whole days of Moho, not in the launch window. So the ship arrives at a wrong time and leaves with a corner in its path.",
  ],
  [
    ["Kerbin station to Mun station", "Kerbin station to Minmus station"],
    "",
    "The Kerbin station lies level here. In the game one tilted by more than about 2 degrees gets fewer launches.",
  ],
  [
    ["KSC to Duna base and back"],
    "loop",
    "Known fault of the game: a loop that docks at a depot when it is home again is not aimed, so it jumps on the way. Without that dock, and as a supply route, it is clean.",
  ],
  [
    ["KSC to Kerbin station and back"],
    "loop",
    "Known fault of the game: a loop that docks at a depot when it is home again waits until the station is back at its recorded place over it. Without that dock, and as a supply route, it leaves much more often.",
  ],
  [["KSC, Minmus station, Minmus base"], "", "The station lies level here. In the game a tilted one gets fewer launches: tilted by 2 degrees about a third as many, by 5 degrees one in about 50 days."],
  [["KSC straight down to Moho base"], "", "Known fault of the game: the path does not lead into Moho's space the way the ship came down in your flight, so there it jumps and turns sharply."],
];
// What is wrong with the way of a trip in the game, worked out from the launches: [[what, how much], ...], what as in the test that has a list
// of all of them (SimulatorTripFaultsTests, Faults), how much the worst of all launches. to: the body it goes to.
function wrongs(g, to) {
  const goal = [to],
    most = {},
    add = (k, v) => (most[k] = Math.max(most[k] || 0, v));
  while (O[goal[goal.length - 1]].par) goal.push(O[goal[goal.length - 1]].par);
  for (const [, , , miss] of g.launches)
    for (const [kind, b, , size, jump] of miss) {
      const into = goal.includes(b);
      if (kind != "edge") size > 2500 && add(`${kind} ${b}`, size);
      else {
        if (jump > 0.05 && !(into && size > 90 && jump <= 2)) add(`${into ? "into" : "out of"} ${b}`, jump);
        if (!into && size > 90) add(`turns ${b}`, size);
      }
    }
  return Object.entries(most);
}
// The same in words, with the cause where it is known. from: the place it starts at
function wrongSay(list, from) {
  if (!list.length) return "";
  const got = (k) => list.filter(([w]) => w.startsWith(k)).map(([w, v]) => [w.slice(k.length + 1), v]),
    spaces = (k) => got(k).map(([b]) => b + "'s"),
    turn = got("turns"),
    off = [...got("dock"), ...got("undock")],
    jumps = [["leaves", spaces("out of")], ["comes into", spaces("into")]].filter((x) => x[1].length),
    say = [
      jumps.length && `it jumps when it ${jumps.map(([how, b]) => `${how} ${list2(b)} space`).join(" and when it ")}`,
      turn.length && `it leaves ${turn[0][0]} with a corner of up to ${nf(turn[0][1], 0)} degrees`,
      off.length && `it stops up to ${km(Math.max(...off.map((x) => x[1])) / 1e3)} from the station`,
    ].filter(Boolean),
    why = !from.g || !got("out of").length
      ? ""
      : got("out of").some(([b]) => b == from.b) && ["Gilly", "Minmus"].includes(from.b)
        ? ` The game cannot time a start from the ground of ${from.b} when the ship circled there for less than one lap, as this test flight did.`
        : " The game does not turn the way out of a ship that starts docked at a base.";
  return `Known fault of the game, on some launches or all: ${list2(say)}.${why}`;
}
const list2 = (l) => l.slice(0, -1).join(", ") + (l.length > 1 ? " and " : "") + l[l.length - 1];
const pol = (r, a) => [r * Math.cos(a), r * Math.sin(a)];
// The true place of a body, seen from the one it goes round and from the north: here nothing is made round or level.
function truly(n, u) {
  const b = (SYS != STOCK && BODIES[SYS][n]) || BODIES.stock[n],
    M = mod(b.M0 + (TAU * (u - (b.epoch || 0))) / O[n].T + Math.PI, TAU) - Math.PI,
    [i, o, w] = [b.inc * RAD, b.lan * RAD, b.arg * RAD];
  let E = b.e < 0.8 ? M : Math.sign(M) * Math.PI;
  for (let k = 0; k < 40; k++) E -= (E - b.e * Math.sin(E) - M) / (1 - b.e * Math.cos(E));
  const x = b.a * (Math.cos(E) - b.e),
    y = b.a * Math.sqrt(1 - b.e * b.e) * Math.sin(E),
    p = x * Math.cos(w) - y * Math.sin(w),
    q = (x * Math.sin(w) + y * Math.cos(w)) * Math.cos(i);
  return [p * Math.cos(o) - q * Math.sin(o), p * Math.sin(o) + q * Math.cos(o)];
}
// The flights of an example in the game: null when there are none here, { no } when the game does not fly it, else Q, the flights as the page
// has them, T0, when the recorded flight ended, and stops, where the ship stops. name: of the example, P: its places on the page.
// g, ways: what was written of it, when it is not one of the examples (trips-view.js).
function gameOf(name, replay, P, g = PLAYED[`${name} | ${replay}`], ways = PLAYED[`${name} | ${replay} | way`]) {
  if (!g) return null;
  if (g.refused) return { no: "The game does not fly this." };
  // a stop has the number and the colour of its place on the page: the next one there on the same body
  const seen = { i: -1 },
    stops = g.stops.map(([b, ground, x, y, deg, turn]) => {
      const n = P.findIndex((p, i) => i > seen.i && (p.b == b || (p.b == DOT && b == "Sun")) && !!p.g == !!(ground || p.b == DOT)),
        at = n < 0 ? {} : P[(seen.i = n)];
      return ground
        ? { at, no: at.o && at.o.no, b, g: 1, lat: x, lon: y, r: O[b].R, th: deg * RAD, w: TAU / turn, T: turn }
        : { at, no: at.o && at.o.no, b, g: 0, h: x, r: O[b].R + x * 1e3, th: y * RAD, w: TAU / deg, T: deg };
    }),
    flown = lengths(g.flown),
    Q = g.launches.map(([L, takes, parts, miss], i) => flight(g, stops, flown, L, takes, parts, miss, ways[i]));
  Q.c = mean(Q.map((r) => r.L));
  // the way home of a test flight cannot always come down at the Space Center
  const end = stops[stops.length - 1],
    away = stops.length > 1 && end.g && end.b == "Kerbin" && Math.abs(end.at.lon + 74.6) < 0.6 && Math.abs(end.lon + 74.6) > 0.6;
  return {
    Q,
    T0: g.from,
    stops,
    ships: g.ships,
    flown: g.flown[g.flown.length - 1],
    home: replay == "route" && fliesHome(g),
    note: [
      (FAULTS.find(([names, how]) => names.includes(name) && (!how || how == replay)) || [])[2],
      away && "The way home of this test flight does not come down at the Space Center, so its depot stands elsewhere on Kerbin.",
    ]
      .filter(Boolean)
      .join(" "),
  };
}
// The time between two of today's launches, which is how often it delivers: several ships under way at once can arrive in another order than they left.
const mean = (L) => (L.length > 1 ? (L[L.length - 1] - L[0]) / (L.length - 1) : null);
// does the recorded flight go on after its last dock? A ship of a route ends there
function fliesHome(g) {
  const kinds = g.flown.filter((_, i) => i % 2 == 0 && i + 2 < g.flown.length).map((k) => g.parts[k][0]);
  return kinds.slice(kinds.lastIndexOf("l")).some((k) => "tod".includes(k));
}
// how long every part of the recorded flight took: { part: [seconds, ...] }
function lengths(parts) {
  const m = {};
  for (let i = 0; i + 2 < parts.length; i += 2) (m[parts[i]] = m[parts[i]] || []).push(parts[i + 3] - parts[i + 1]);
  return m;
}
const PART = { g: "load", u: "up", d: "down", c: "circ", t: "trip", o: "out", i: "in", p: "past", l: "load", "w on": "trip" };
function flight(g, stops, flown, L, takes, parts, miss, way) {
  const ph = [],
    used = {},
    rest = (i) => ph[i - 1] && ph[i - 1].game.kind[0] == "w" && ph.slice(0, i - 1).reverse().find((q) => q.game.kind[0] != "w"); // before the wait
  for (let i = 0; i + 2 < parts.length; i += 2) {
    const [kind, b, lap = 0, burn = 0] = g.parts[parts[i]],
      z = rest(i / 2),
      // a wait in the middle of a part: what comes after it is still that part of the recorded flight
      on = z && kind[0] != "w" && z.game.kind == kind && z.game.b == b ? z.game.on || z : null,
      nth = on || kind[0] == "w" ? -1 : (used[parts[i]] = (used[parts[i]] || 0) + 1) - 1,
      a = L + parts[i + 1],
      e = L + parts[i + 3 < parts.length ? i + 3 : i + 2];
    if (on) on.game.all += e - a;
    ph.push({
      k: PART[kind] || "wait",
      a,
      b: e,
      // the rest of the page asks a part for its trip: here there is none
      r: { Tp: lap, l: { X: {}, Y: {} } },
      game: { kind, b, lap, burn, way: way && way[i / 2], was: (flown[parts[i]] || [])[nth], all: e - a, on },
    });
  }
  // where the ship is at the start of every part, and where it goes: a stop, or nothing on the way
  let at = 0,
    landed = false,
    docked = false;
  ph.forEach((p, i) => {
    const z = p.game,
      next = stops[at + 1];
    // a docked stop with a wait in it is one stop
    if (z.kind == "l") {
      if (!landed && !docked && next) at++;
      docked = true;
    } else if (z.kind[0] != "w") docked = false;
    if (z.kind == "d" && next && next.g && next.b == z.b) {
      z.to = next;
      at++;
      landed = true;
    }
    if (z.kind == "u" || z.kind == "o" || z.kind == "t") landed = false;
    z.at = stops[at];
    z.next = stops[at + 1];
    z.before = ph[i - 1];
    z.after = ph[i + 1];
  });
  // a dock or a landing that is not where its place is, and a corner or a jump at the edge of a body's space, at the part it ends
  const o = [{ x: 0, l: { X: { ...stops[0].at, o: stops[0] }, Y: {} } }];
  for (const [what, b, t, size, spheres] of miss) {
    const p = ph.find((p) => Math.abs(p.b - L - t) < 2) || ph.find((p) => L + t < p.b) || ph[ph.length - 1];
    if (what == "edge") p.game.corner = [b, size, spheres];
    else {
      const to = p.game.to || (p.game.after && p.game.after.game.at) || p.game.next || p.game.at;
      p.game.miss = [to, size];
      o.push({ x: 0, miss: size, l: { X: {}, Y: to.at } });
    }
  }
  // a jump on the way, where one part ends and the next begins round the same body
  ph.forEach((p, i) => {
    const q = ph[i - 1];
    if (!way || !q || q.game.b != p.game.b || p.game.kind[0] == "w" || q.game.kind[0] == "w") return;
    const [a, b] = [onGame(q, q.b), onGame(p, p.a)],
      off = a && b ? Math.hypot(a[0] - b[0], a[1] - b[1]) : 0;
    if (b && off > 0.03 * Math.hypot(...b) + 2e4) p.game.jump = off;
  });
  return { L, got: L + takes, end: Math.max(L + takes, ph.length ? ph[ph.length - 1].b : 0), ph, o, drawn: !!way };
}
// The place of the ship seen from the body of its part: smooth through the points of the way, null where there is none.
function onGame(p, u) {
  const w = p.game.way;
  if (!w || !w.length) return null;
  const n = w.length / 3,
    x = Math.min(1000, Math.max(0, (1000 * (u - p.a)) / Math.max(1e-6, p.b - p.a)));
  let i = 0;
  while (i < n - 2 && w[3 * i + 3] < x) i++;
  if (n < 2) return pol(w[1] * 1e3, w[2] / 1e3);
  const S = (j) => w[3 * j],
    step = (j, d) => (w[3 * j + 3 + d] - w[3 * j + d]) / Math.max(1e-9, S(j + 1) - S(j)),
    slope = (j, d) => {
      if (!j) return step(0, d);
      if (j == n - 1) return step(n - 2, d);
      const [a, b] = [S(j) - S(j - 1), S(j + 1) - S(j)];
      return (step(j - 1, d) * b + step(j, d) * a) / Math.max(1e-9, a + b);
    },
    h = S(i + 1) - S(i),
    f = h ? (x - S(i)) / h : 0,
    v = (d) =>
      w[3 * i + d] * (1 + 2 * f) * (1 - f) ** 2 + slope(i, d) * h * f * (1 - f) ** 2 + w[3 * i + 3 + d] * f * f * (3 - 2 * f) + slope(i + 1, d) * h * f * f * (f - 1);
  return pol(Math.max(0, v(1)) * 1e3, v(2) / 1e3);
}
// the way up to a moment, one lap of it at most, with points close enough to draw it
function wayOf(p, to) {
  const w = p.game.way || [],
    end = Math.min(to, p.game.lap ? p.a + p.game.lap : p.b),
    s = [];
  for (let i = 0; i + 3 < w.length; i += 3) {
    const [a, b] = [w[i], w[i + 3]].map((x) => p.a + (x / 1000) * (p.b - p.a)),
      n = Math.max(8, Math.ceil(Math.abs(w[i + 5] - w[i + 2]) / 70));
    for (let j = 0; j < n; j++) {
      const u = a + ((b - a) * j) / n;
      if (u <= end) s.push(onGame(p, u));
    }
  }
  return w.length && end > p.a ? [...s, onGame(p, end)] : s;
}
const farOut = (p) => {
  if (!p.game.top) {
    p.game.top = 0;
    for (let i = 1; i < (p.game.way || []).length; i += 3) p.game.top = Math.max(p.game.top, p.game.way[i] * 1e3);
  }
  return p.game.top;
};
// half the width of the picture that follows the ship. On the way out of a body's space, and into it, the picture grows and shrinks with the ship.
function reachGame(p, u) {
  const z = p.game,
    R = O[z.b].R,
    top = farOut(p);
  if (["o", "i", "p"].includes(z.kind)) {
    const v = onGame(p, u);
    return Math.max(2.5 * R, v ? 1.35 * Math.hypot(...v) : top);
  }
  const moon = [z.before, z.after].map((q) => q && q.game.b).find((b) => b && O[b].par == z.b);
  return Math.max(1.15 * R, 1.04 * top, moon ? 1.05 * O[moon].a : 0, ...[z.at, z.next].map((s) => (z.kind != "u" && z.kind != "d" && s && s.b == z.b ? 1.05 * s.r : 0)));
}
// ---- the words
const stopName = (s) => (s && s.at.name ? nm(s.at) : "its next stop");
function whatGame(p) {
  const z = p.game,
    b = the(z.b),
    docks = z.after && z.after.game.kind == "l" && z.next,
    laps = z.lap ? (p.b - p.a) / z.lap : 0;
  const from = z.before && z.before.game.b,
    to = z.after && z.after.game.b;
  switch (z.kind) {
    case "u": return `Takes off from ${z.at.g && z.at.b == z.b ? stopName(z.at) : b} and climbs`;
    case "d": return `Comes down to ${z.to ? stopName(z.to) : "the ground"}`;
    case "g": return `Stands on the ground at ${stopName(z.at)}`;
    case "l": return `Docked at ${stopName(z.at)}`;
    case "o": return `Flies out of ${b}'s space`;
    case "i": return `Falls towards ${b}`;
    case "p": return `Passes ${b}`;
    case "t":
      return to && to != z.b && O[to].par == z.b
        ? `Flies ${from && from != z.b && O[from].par == z.b ? `from ${the(from)} ` : ""}to ${the(to)}`
        : docks ? `Flies to ${stopName(z.next)}` : `Flies to its next orbit round ${b}`;
    case "c": return `Circles ${b}${laps > 0.95 ? `, ${nf(laps, 1)} laps of ${dur(z.lap)}` : ""}${docks ? ` and closes in on ${stopName(z.next)}` : ""}`;
    case "w ground": return "Waits on the ground";
    case "w edge": return `Hangs still at the edge of ${b}'s space`;
    case "w leaving": return `Hangs still at the edge of ${b}'s space before it leaves`;
    case "w on": return `Flies on to ${b}`;
  }
  return O[z.b].par ? `Goes on round ${b}` : "Flies on round the Sun";
}
function whyGame(p) {
  const z = p.game,
    say = [];
  if (z.kind[0] == "w") say.push(z.kind == "w ground" ? "until the game launches it" : z.kind == "w orbit" ? "the recording stands still meanwhile" : z.kind == "w on" ? "the way takes that much longer than in your flight" : "until the next part of the flight fits");
  else if (z.was != null) {
    const d = z.all - z.was;
    if (Math.abs(d) > Math.max(30, 0.02 * z.was)) say.push(`${dur(Math.abs(d))} ${d > 0 ? "longer" : "shorter"} than in your flight`);
  }
  if (z.kind != "c" && z.burn >= 20) say.push(`begins with a burn, ${ms(z.burn)} in your flight`);
  if (z.jump) say.push(`the ship jumps ${km(Math.round(z.jump / 1e3))} before it`);
  if (z.corner) {
    const [b, deg, off] = z.corner;
    say.push(`${off > 0.05 ? "the ship jumps" : `its path has a corner of ${some(Math.round(deg), "degree")}`} at the edge of ${the(b)}'s space`);
  }
  return say.join(", ");
}
const missGame = (p) => (p.game.miss ? `${cap(stopName(p.game.miss[0]))} is ${km(Math.round(p.game.miss[1] / 1e3))} away` : "");
// one or two sentences on the time between two launches. Why a launch does not fit earlier the game does not say
function whyGameFlies(G, Q) {
  const mean = (f) => Q.reduce((a, r) => a + f(r) - r.L, 0) / Q.length,
    lasts = mean((r) => r.end),
    tot = loop() ? lasts : mean((r) => r.got),
    c = (Q[Q.length - 1].L - Q[0].L) / (Q.length - 1),
    ships = Math.max(G.ships, lasts > c + 60 ? Math.round(lasts / c) : 1);
  if (ships > 1) return `One flight takes ${dur(tot)}, so up to ${ships} ${loop() ? "copies" : "ships"} are under way at once. One leaves every ${dur(c)} on average.`;
  const idle = c - lasts;
  return `One flight takes ${dur(tot)}. The next ${loop() ? "copy" : "ship"} leaves ${idle > 0.05 * c ? `${dur(idle)} on average after it is over, when the next launch fits.` : "as soon as it is over."}`;
}
