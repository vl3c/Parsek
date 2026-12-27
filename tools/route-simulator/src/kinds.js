// ---- what a ship is doing at every moment of a flight, by one rule for the Ideal and for Today's game, so that a colour, a number or a word
// means the same for both. No page parts here: check/kinds.js reads this file too.
//   e  the engine is on: a climb or a landing. A burn on the way is a moment here, not a stretch
//   c  coasts with the engine off: to its next stop, or for less than one lap of an orbit
//   o  circles: whole laps of one orbit, until something is in place
//   s  at a stop
//   w  waits: docked, on the ground, or held still far out
const STOPS = 600; // a stop of the game's test flights lasts ten minutes: what is longer is a wait
const KINDS = new WeakMap();
// { kinds: [[kind, from, to], ...] in order, burns: [[when, 1 at the start of what follows or -1 at the end of what was before], ...] }
function doing(r) {
  let d = KINDS.get(r.ph);
  if (!d) KINDS.set(r.ph, (d = r.ph.length && r.ph[0].game ? doingGame(r) : doingRules(r)));
  return d;
}
function kindsOf(kinds) {
  const add = (k, a, b) => {
      const z = kinds[kinds.length - 1];
      if (b - a < 1e-3) return;
      if (z && z[0] == k && Math.abs(z[2] - a) < 1e-3) z[2] = b;
      else kinds.push([k, a, b]);
    },
    // a climb is flown first and the rest is coasted, a landing the other way round
    part = (b, x, y, up) => {
      const e = burnTime(b),
        n = y - x < 2 * e ? y - x : e;
      if (up) add("e", x, x + n);
      add("c", up ? x + n : x, up ? y : y - n);
      if (!up) add("e", y - n, y);
    },
    laps = (lap, x, y) => {
      const n = lap > 0 ? Math.floor((y - x) / lap + 0.02) : 0,
        e = Math.min(y, x + n * lap);
      if (n) add("o", x, e);
      add("c", n ? e : x, y);
    };
  return { add, part, laps };
}
function doingRules(r) {
  const kinds = [],
    burns = [],
    { add, part, laps } = kindsOf(kinds);
  for (const { k, a, b, r: z } of r.ph) {
    const l = z.l;
    if (k == "load") add("s", a, b);
    else if (k == "wait" || k == "off" || (k == "circ2" && z.hold)) add("w", a, b);
    else if (k == "up") part(l.X.b, a, b, true);
    else if (k == "down") part(l.Y.b, a, b, false);
    else if (k == "circ") laps(z.Tp, a, b);
    else if (k == "circ2") laps(z.Tb, a, b);
    else if (l.kind == "hop") {
      const e = Math.min((b - a) / 3, burnTime(l.X.b));
      add("e", a, a + e);
      add("c", a + e, b - e);
      add("e", b - e, b);
    } else add("c", a, b);
  }
  for (const z of r.o) {
    const l = z.l;
    if (l.kind == "hop") continue;
    const down = z.dock - l.Y.dn,
      later = z.nb && !z.hold && down > z.E + 1; // it circles before it docks or lands
    // it leaves its station for the orbit on which it waits
    if (!l.X.g && z.n && z.G - z.L > 1) burns.push([z.L, 1]);
    // after a pass it flies on without one, or with the one of the pass
    if (!z.after && !l.from) burns.push([z.G, 1]);
    if (z.near) {
      if (Math.abs(z.near.burn) >= 1) burns.push([z.E, 1]);
    } else if (!l.in && (!l.Y.g || later)) burns.push([z.E, -1]);
    if (later) burns.push([down, -1]);
  }
  return { kinds, burns: burns.sort((a, b) => a[0] - b[0]) };
}
function doingGame(r) {
  const kinds = [],
    burns = [],
    { add, part, laps } = kindsOf(kinds);
  let left = STOPS;
  r.ph.forEach((p, i) => {
    const { a, b, game: z } = p,
      to = docksAt(p);
    if (z.kind == "l" || z.kind == "g") {
      const s = Math.min(b - a, left);
      left -= s;
      add("s", a, a + s);
      add("w", a + s, b);
      return;
    }
    if (z.kind == "w ground" || z.kind == "w edge" || z.kind == "w leaving") return add("w", a, b);
    left = STOPS;
    if (z.burn > 0) burns.push([a, 1]);
    // it comes on another orbit than the station's, so it burns to stay beside it
    if (to && !(z.kind == "c" && Math.abs(z.lap / to.T - 1) < 0.01)) burns.push([b, -1]);
    if (z.kind == "u") part(z.b, a, b, true);
    else if (z.kind == "d") part(z.b, a, b, false);
    else if (z.kind == "c") laps(z.lap, a, b);
    else if (z.kind == "w orbit") add(addsLaps(z) ? "o" : "c", a, b);
    else {
      const m = Math.min(b - a, z.on ? 0 : moreLaps(p));
      add("o", a, a + m);
      add("c", a + m, b);
    }
  });
  return { kinds, burns };
}
// The game adds laps to a stretched orbit without a word: then that part takes far longer than in the recorded flight. How much longer, else 0.
const moreLaps = ({ game: z }) => (z.kind == "t" && O[z.b].par && z.was && z.all > 1.5 * z.was ? z.all - z.was : 0);
// A flight that goes on for longer in the middle of a part: on the way from one station to another round the same body that is whole laps, on any
// other way it is only a stretch of the coast. check/kinds.js holds this to the ways that are in the files.
const addsLaps = (z) => !!O[z.b].par && [z.at, z.next].every((s) => s && !s.g && s.b == z.b);
// the station in orbit at which this part of a flight of the game ends, else nothing. A ship of a route is gone when it docks.
const docksAt = ({ game: z }) => {
  const s = z.next;
  return s && !s.g && s.b == z.b && (z.after ? z.after.game.kind == "l" : "ct".includes(z.kind)) ? s : null;
};
// how long a flight does each of them, in seconds
function sums(r) {
  const m = { e: 0, c: 0, o: 0, s: 0, w: 0 };
  for (const [k, a, b] of doing(r).kinds) m[k] += b - a;
  return m;
}
