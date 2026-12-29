// ---- "Today's game" of the numbered examples: not worked out here but read from PLAYED (game.json), what the game's own scheduler and
// replay do with a test flight of each example, as a supply route and as a looped mission. SimulatorGameTests in Source/Parsek.Tests
// writes it and fails when the game does something else. What each number is: SimulatorGame.Write there. For a route of one's own the
// page can only estimate (today.js).
// What is known to be wrong in the game today, said under the examples that show it: [examples, "route", "loop" or "" for both, the text].
// Take a line out with the PR that corrects the game.
const FAULTS = [
  [
    ["Kerbin station to Mun station", "Kerbin station to Minmus station"],
    "",
    "The Kerbin station lies level here. In the game one tilted by more than about 2 degrees gets fewer launches.",
  ],
  [["KSC, Minmus station, Minmus base"], "", "The station lies level here. In the game a tilted one gets fewer launches: tilted by 2 degrees about a third as many, by 5 degrees one in about 50 days."],
];
// What is wrong with the ways of a trip in the game, worked out from the launches: [[what, how much, the launches that have it, the least corner], ...], what
// as in the test that has a list of all of them (SimulatorTripFaultsTests, Faults), how much the worst of all launches.
function wrongs(g) {
  const all = {},
    add = (k, v, i, corner = 0) => {
      const w = (all[k] = all[k] || [k, 0, [], corner]);
      w[3] = Math.min(w[3], corner);
      w[1] = Math.max(w[1], v);
      if (!w[2].includes(i)) w[2].push(i);
    };
  g.launches.forEach(([, , , miss], i) => {
    const gone = {}; // out of sight in two parts of the flight, one after the other
    for (const [kind, b, , size, jump] of miss)
      if (kind == "into" || kind == "out") {
        if (jump > 0.05) add(`${kind} ${b}`, jump, i + 1, size);
        if (kind == "out" && size > 90) add(`turns ${b}`, size, i + 1);
      } else if (kind == "hidden") gone[b] = (gone[b] || 0) + size;
      else if (kind != "flash" && size > 2500) add(`${kind} ${b}`, size, i + 1);
    for (const b in gone) if (gone[b] >= 60) add(`hidden ${b}`, gone[b], i + 1);
  });
  return Object.values(all);
}
// The same in words, with the cause where it is known. n: how many launches there are
function wrongSay(list, n) {
  const got = (k) => list.filter(([w]) => w.startsWith(k + " ")).map(([w, v, on, corner]) => ({ b: w.slice(k.length + 1), v, on, corner })),
    space = (b) => the(b) + "'s space",
    on = (L) => (L.length == n ? "On every launch shown" : `On launch${L.length > 1 ? "es" : ""} ${list2(L.map(String))} of the first ${n}`),
    far = (x) => km(Number((x.v * O[x.b].soi / 1e3).toPrecision(2))),
    say = [
      // Only a way in that would turn sharply is stepped over on purpose: about 90 degrees, less where it leaves the planets' plane.
      ...got("into").map((x) => {
        const meant = x.corner > 60 && !got("hidden").some((y) => y.b == x.b),
          what = `the ship jumps when it comes into ${space(x.b)}, by up to ${far(x)}`;
        return meant ? `${on(x.on)} ${what}: the way in that fits would turn too sharply there.` : `Known fault of the game: ${lower(on(x.on))} ${what}.`;
      }),
      ...got("out").map((x) => `Known fault of the game: ${lower(on(x.on))} the ship jumps when it leaves ${space(x.b)}.`),
      ...got("turns").map((x) => `Known fault of the game: ${lower(on(x.on))} it leaves ${space(x.b)} with a corner of up to ${nf(x.v, 0)} degrees.`),
      ...[...got("dock"), ...got("undock")].map((x) => `Known fault of the game: ${lower(on(x.on))} it stops up to ${km(Math.round(x.v / 1e3))} from the station.`),
      ...got("hidden").map((x) => `Known fault of the game: ${lower(on(x.on))} the ship is not drawn for ${dur(x.v)} at ${the(x.b)}.`),
    ];
  return say.join(" ");
}
const lower = (t) => t[0].toLowerCase() + t.slice(1);
const list2 = (l) => l.slice(0, -1).join(", ") + (l.length > 1 ? " and " : "") + l[l.length - 1];
const pol = (r, a) => [r * Math.cos(a), r * Math.sin(a)];
// The true place of a body, seen from the one it goes round and from the north: here nothing is made round or level.
function truly(n, u) {
  const b = bodiesOf(SYS)[n],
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
// how far out a body goes on its true way
const widest = (n) => O[n].a * (1 + bodiesOf(SYS)[n].e);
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
    flown: replay == "route" ? upToTheLastStop(g) : g.flown[g.flown.length - 1],
    note: [
      wrongSay(wrongs(g), g.launches.length),
      (FAULTS.find(([names, how]) => names.includes(name) && (!how || how == replay)) || [])[2],
      away && "The way home of this test flight does not come down at the Space Center, so its depot stands elsewhere on Kerbin.",
    ]
      .filter(Boolean)
      .join(" "),
  };
}
// The time between two of today's launches, which is how often it delivers: several ships under way at once can arrive in another order than they left.
const mean = (L) => (L.length > 1 ? (L[L.length - 1] - L[0]) / (L.length - 1) : null);
// How long the recorded flight took until it docked for the last time, where a ship of a route ends too.
function upToTheLastStop(g) {
  let end = g.flown[g.flown.length - 1];
  for (let i = 0; i + 2 < g.flown.length; i += 2) if (g.parts[g.flown[i]][0] == "l") end = g.flown[i + 1];
  return end;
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
    if (what == "into" || what == "out") p.game.corner = [b, size, spheres];
    else if (what == "flash") p.game.flash = [b, size];
    else if (what == "hidden") (ph.find((q) => q.a - L - 1 <= t && t < q.b - L) || p).game.hidden = size;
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
// The curves of a way: a height of -1 ends one, and the ship is not drawn from there to the next point.
function curves(z) {
  if (z.curves) return z.curves;
  const all = (z.curves = []);
  let c = [];
  for (let i = 0; i < (z.way || []).length; i += 3) {
    const at = z.way.slice(i, i + 3);
    if (at[1] >= 0) c.push(...at);
    if (at[1] < 0 || i + 3 >= z.way.length) {
      if (c.length) all.push({ w: c, from: all.length ? c[0] : 0, to: at[1] < 0 ? at[0] : 1000 });
      c = [];
    }
  }
  return all;
}
// The place of the ship seen from the body of its part: smooth through the points of the way, null where there is none.
function onGame(p, u) {
  const at = Math.min(1000, Math.max(0, (1000 * (u - p.a)) / Math.max(1e-6, p.b - p.a))),
    c = curves(p.game).find((c) => at >= c.from && at <= c.to);
  if (!c) return null;
  const w = c.w,
    n = w.length / 3,
    x = Math.min(w[3 * n - 3], Math.max(w[0], at));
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
  const end = Math.min(to, p.game.lap ? p.a + p.game.lap : p.b),
    s = curves(p.game).flatMap((c) => curveOf(p, c.w, end));
  return s.length && end > p.a ? [...s, onGame(p, end)].filter(Boolean) : s;
}
function curveOf(p, w, end) {
  const s = [];
  for (let i = 0; i + 3 < w.length; i += 3) {
    const [a, b] = [w[i], w[i + 3]].map((x) => p.a + (x / 1000) * (p.b - p.a)),
      n = Math.max(8, Math.ceil(Math.abs(w[i + 5] - w[i + 2]) / 70));
    for (let j = 0; j < n; j++) {
      const u = a + ((b - a) * j) / n;
      if (u <= end) s.push(onGame(p, u));
    }
  }
  return s.filter(Boolean);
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
  return Math.max(1.15 * R, 1.04 * top, moon ? 1.05 * widest(moon) : 0, ...[z.at, z.next].map((s) => (z.kind != "u" && z.kind != "d" && s && s.b == z.b ? 1.05 * s.r : 0)));
}
// ---- the words
const stopName = (s) => (s && s.at.name ? nm(s.at) : "its next stop");
function whatGame(p) {
  const z = p.game,
    b = the(z.b),
    docks = docksAt(p),
    // it stands in the station's orbit already
    beside = docks && z.kind == "c" && Math.abs(z.lap / docks.T - 1) < 0.01,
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
    case "c":
      if (laps > 0.98) return `Circles ${b}, ${nf(laps, 1)} laps of ${dur(z.lap)}${docks ? `, and closes in on ${stopName(z.next)}` : ""}`;
      return docks ? `${beside ? "Closes in on" : "Coasts to"} ${stopName(z.next)}` : `Coasts round ${b}`;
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
  if (z.kind[0] == "w") say.push(z.kind == "w ground" ? "until the game launches it" : z.kind == "w orbit" && addsLaps(z) ? "laps that your flight did not have" : z.kind == "w orbit" || z.kind == "w on" ? "the way takes that much longer than in your flight" : "until the next part of the flight fits");
  else if (z.was != null) {
    const d = z.all - z.was;
    if (Math.abs(d) > Math.max(30, 0.02 * z.was)) say.push(moreLaps(p) ? `${dur(d)} of it on added laps` : `${dur(Math.abs(d))} ${d > 0 ? "longer" : "shorter"} than in your flight`);
  }
  if (z.burn >= 20 || (z.kind == "c" && z.burn >= 1)) say.push(`begins with a burn, ${ms(z.burn)} in your flight`);
  if (z.jump) say.push(`the ship jumps ${km(Math.round(z.jump / 1e3))} before it`);
  if (z.corner) {
    const [b, deg, off] = z.corner,
      jump = (off * O[b].soi) / 1e3,
      far = off > 0.05 || jump > 0.9 ? `the ship jumps ${km(Number(jump.toPrecision(2)))}` : "",
      bend = deg > 5 && !(off > 0.05) ? `its path has a corner of ${some(Math.round(deg), "degree")}` : "";
    if (far || bend) say.push(`${[far, bend].filter(Boolean).join(" and ")} at the edge of ${the(b)}'s space`);
  }
  if (z.flash) say.push(`for about one frame at the edge of ${the(z.flash[0])}'s space the ship is drawn ${km(Math.round(z.flash[1] / 1e3))} away from its path`);
  if (z.hidden) say.push(`the ship is not drawn for ${dur(z.hidden)}`);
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
// ---- "How each trip is timed", where the launches are the game's own. The words of today.js tell what its estimate does, and that is behind the game
// in places: there it waits for a moon to come back, or does not time a trip at all. m: a trip of methods() (methods.js). Gives { old, st } anew.
const SEEN = "Timed by the game itself: any wait is in the list of parts above.",
  AHEAD = [
    ["Waits until both moons are back at their recorded places.", (m) => GAME[m.id].turned],
    ["Waits until the moon is back at its recorded place.", ({ l }) =>
      O[l.X.b].par == l.Y.b
        ? "Leaves the moon when the place it flies to will be there on arrival, or takes a little longer on the way for that. The way is turned to where the moon is when the ship leaves it."
        : "Leaves so that the moon is in place on arrival. The whole flight is turned to where the moon is now, with one burn on the way when the moon is tilted."],
    ["Waits far out until the other moon is back at its recorded place.", () => "Arrives when the other moon is in place: the way there takes longer for that, or the ship waits far out."],
    ["As recorded, not timed.", () => SEEN],
    ["Not worked out.", () => SEEN],
    ["Shown as if the flight circled the planet first: a new path for every launch window. Without that orbit it is flown as recorded. The game leaves", () => "A new path for every launch window. Leaves"],
    [" This picture still shows the older game: flown as recorded, with the planets where they happen to be.", () => ""],
  ],
  asPlayed = (m) => ({
    old: AHEAD.reduce((s, [a, b]) => (s.includes(a) ? s.replace(a, b(m)).replace(" The station it leaves is not timed.", "") : s), m.old),
    st: m.st.replace(", more often than shown here", "").replace("Not built.", "Built, without circling at either end."),
  });
