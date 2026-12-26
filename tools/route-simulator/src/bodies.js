// ---- the planet systems, from bodies.json. The page draws every orbit round, in one plane and running forwards; what the
// rules need to know of the real orbit (tilted, stretched, backwards) is worked out here, once, as a property of the body. No
// rule names a body.
const TAU = 2 * Math.PI,
  RAD = Math.PI / 180,
  KD = 21600,
  KY = 426 * KD;
const per = (mu, a) => TAU * Math.sqrt((a * a * a) / mu), // seconds for one lap
  mod = (x, m) => ((x % m) + m) % m,
  near = (x, m) => {
    const e = mod(x, m);
    return e > m / 2 ? e - m : e;
  };
const O = {}, // name: { n, par, mu, R, atm, a, T, l0, ... }
  NAMES = [], // the planets outwards from the Sun, each followed by its moons
  GR = []; // the same, one list for each planet
let SYS = "";
const STOCK = "stock",
  SYSTEMS = { [STOCK]: "Stock", opm: "With Outer Planets Mod" }; // the keys are those of bodies.json and of the page address
// A station in an orbit round the Sun, between Kerbin and Duna: a body without a pull of its own, which always shows its
// dock the same way. It is not in NAMES, so no list of planets offers it.
const DOT = "Sun station",
  DOT_AT = { par: "Sun", gm: 1e3, R: 1, air: 0, top: 0, a: 17.2e9, e: 0, inc: 0, lan: 0, start: 180 / Math.PI, soi: 1e3, rot: null, low: 0, mid: 0, the: 1, col: "var(--s2)" };
function useSystem(name) {
  if (name == SYS) return;
  const D = { ...BODIES.stock, ...(name == STOCK ? {} : BODIES[name]), [DOT]: DOT_AT },
    mu = (b) => b.gm || b.g * 9.80665 * b.R ** 2; // the game's own number for 1 g
  for (const n in O) delete O[n];
  for (const [n, b] of Object.entries(D)) {
    const p = b.par && mu(D[b.par]),
      T = p ? TAU * Math.sqrt(b.a ** 3 / p) : 0;
    O[n] = {
      n,
      par: b.par,
      mu: mu(b),
      R: b.R,
      air: b.air > 0,
      atm: b.air || b.top || 0, // the height of the air, or of the highest ground
      min: b.air || b.top != null ? Math.ceil((b.air || b.top) / 1e3 + ((b.air || b.top) > 2e4 ? 10 : 3)) : b.low,
      a: b.a || 0,
      T,
      l0: ((b.start != null ? b.start : p ? mod(b.lan + b.arg + (b.M0 - (TAU * (b.epoch || 0)) / T) / RAD, 360) : 0) * TAU) / 360,
      soi: b.soi || b.a * (mu(b) / p) ** 0.4,
      lo: b.low,
      mid: b.mid,
      the: !!b.the,
      ground: !!b.par && !b.gas,
      col: b.col,
      ...turning(b, T),
      // its plane against the plane of its planet's equator. A body that runs backwards is drawn running forwards
      plane: { inc: (b.inc > 90 ? 180 - b.inc : b.inc) * RAD, lan: b.lan * RAD },
      steep: null,
    };
  }
  for (const n in O) O[n].steep = steepOf(D[n], O[n]);
  // outwards, every body followed by all that goes round it
  const from = (n) => [n, ...Object.keys(O).filter((m) => O[m].par == n && m != DOT).sort((x, y) => O[x].a - O[y].a).flatMap(from)],
    root = Object.keys(O).find((n) => !O[n].par);
  NAMES.splice(0, Infinity, ...from(root));
  GR.splice(0, Infinity, [root], ...NAMES.filter((n) => O[n].par == root).map(from));
  SYS = name;
}
// How the ground turns, seen in the plane of the body's orbit. T0: seconds for one turn. w: radians per second; less than 0 where the body
// runs round its planet backwards (Thatmo): the page draws every orbit forwards, so its ground turns the other way.
// same: it always shows its planet the same side. The game's `tidallyLocked` only makes one turn last as long as one lap
// (CelestialBody.CBUpdate: rotationPeriod = orbit.period, always turning eastwards), so a body that runs backwards does not
// keep one side to its planet: the planet rises twice in every lap.
function turning(b, T) {
  const back = b.inc > 90,
    r = b.rot || T,
    same = !!b.par && !back && Math.abs(r / T - 1) < SAME;
  return { same, T0: same ? T : r, w: (back ? -TAU : TAU) / (same ? T : r) };
}
// ---- the limits between one kind of body and another, all in one place
// a turn that is this near to the lap is the same: over one lap the ground moves by less than a degree
const SAME = 2e-3,
  // two bodies whose laps differ by less than this never move against each other in the time that a route is flown (Polta and
  // Priax share one orbit): no window comes or goes between them, it is always there
  STILL = 1e-6,
  // the ground of a planet that turns this nearly with its moon always has the moon at the same place in its sky: waiting for a
  // better one makes no sense (Duna and Ike; Plock and Karen, which move 5 degrees a year)
  CREEP = 1e-3,
  // the longest a route waits for its start to come back under the way to a moon before it circles instead
  LONG = KY;
// A flight that is turned as a whole round the axis of the planet, to where its moon is now, keeps its height above the
// planet's equator and its distance from the planet. A tilted or stretched orbit moves the moon away from there. Where that
// can be more than the size of the moon's space, the turned flight can miss it: the moon is steep, and the ship has to change
// its plane on the way. Stock: Minmus, Gilly, Bop and Pol are, and the Mun, Ike, Laythe, Vall and Tylo are not.
function steepOf(b, o) {
  return o.par && O[o.par].par && 2 * o.a * (Math.sin(o.plane.inc) + (b.e || 0)) > o.soi ? o.plane : null;
}
const locked = (b) => O[b].same,
  rot = (b) => O[b].T0, // seconds for one turn of the ground
  hasGround = (b) => O[b].ground,
  the = (n) => (O[n].the ? "the " + n : n),
  The = (n) => (O[n].the ? "The " + n : n);
// the lowest and the highest orbit that the page offers, km
const hmin = (n) => O[n].min,
  hmax = (n) => {
    const k = NAMES.filter((m) => O[m].par == n).map((m) => O[m].a);
    return Math.floor(Math.min(O[n].par ? 0.5 * O[n].soi : 1e13, ...k.map((a) => 0.8 * a)) / 1e3 - O[n].R / 1e3);
  };
// n and all it goes round, outwards
const up = (n) => {
  const l = [n];
  while (O[n].par) l.push((n = O[n].par));
  return l;
};
useSystem(STOCK);
// How long the engine burns from the ground of b to its low orbit, or for a landing from it, in seconds: at 12 m/s each second, the most that the
// test flights of the game climb and land with.
const burnTime = (b) => {
  const r = O[b].R + O[b].lo * 1e3;
  return Math.max(60, (TAU * r) / per(O[b].mu, r) / 12);
};
