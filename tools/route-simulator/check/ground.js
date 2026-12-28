// Ground launches of the detail view, checked with a second way to find the station: step along its orbit second by second.
require("./rules.js")("model.js", "ground.js");
// place of a station: radius and angle by adding up equal areas, from the lowest point on
function walk(c, seconds) {
  const e = c.eB,
    p = c.aB * (1 - e * e),
    h = Math.sqrt(c.mu * p),
    n = 20000,
    dt = seconds / n;
  let nu = c.nM;
  const f = (x) => (h * (1 + e * Math.cos(x)) ** 2) / (p * p);
  for (let i = 0; i < n; i++) nu += dt * f(nu + (dt / 2) * f(nu));
  const r = p / (1 + e * Math.cos(nu)),
    a = Math.PI + nu - c.nM;
  return [r * Math.cos(a) * Math.cos(c.tilt), r * Math.sin(a), r * Math.cos(a) * Math.sin(c.tilt)];
}
let bad = 0,
  n = 0;
// the place on a stretched path (kepE), up to the most stretched ones: far trips and small stations need them. Every view draws with it
for (const e of [0, 0.3, 0.6, 0.79, 0.81, 0.9, 0.95, 0.9707, 0.9731, 0.9735, 0.9765, 0.98, 0.99, 0.995])
  for (let k = 0; k <= 2000; k++) {
    const M = (TAU * k) / 2000,
      E = kepE(M, e);
    n++;
    if (!(Math.abs(E - e * Math.sin(E) - M) < 1e-9)) {
      bad++;
      console.log("BAD place on a path stretched by", e, "at", M);
    }
  }
// the low orbit first: the ship stands over its launch site at the start and where the path begins at the end, the station is at the
// recorded place, and the wait there is less than a lap
for (const [body, orbit, turn] of [
  ["Kerbin", [100, 500], 30],
  ["Kerbin", [250, 3000], 200],
  ["Mun", [20, 200], 0],
  ["Duna", [60, 60], 0],
]) {
  const c = pad(body, orbit, 0, turn, true),
    ph = c.tau + 0.3 * c.TB;
  let end = 0;
  for (const r of chain((d) => padGen(c, d, ph), 8)) {
    const site = -Math.PI / 2 + (TAU * r.L) / c.TA,
      off = [near(r.at(r.L + c.up) - site - Math.PI / 2, TAU), near(r.at(r.G), TAU), near(r.dock - ph, c.TB) / c.TB, r.dock - r.G - c.tau + c.up];
    n++;
    if (r.L < end || off.some((x) => Math.abs(x) > 1e-5) || r.G - r.L - c.up > 4.4 * c.up || r.L - end > 1.1 * c.TB + 4.4 * c.up) {
      bad++;
      console.log("BAD low orbit", body, orbit, off, r.L - end);
    }
    end = r.dock;
  }
}
for (const [body, orbit, tilt, turn] of [
  ["Kerbin", [150, 150], 0, 0],
  ["Kerbin", [203, 215], 0.1, 90],
  ["Kerbin", [150, 150], 5, 0],
  ["Kerbin", [250, 250], 30, 0],
  ["Kerbin", [150, 150], 175, 0],
  ["Kerbin", [100, 1500], 2, 40],
  ["Mun", [20, 60], 1, 200],
]) {
  const c = pad(body, orbit, tilt, turn),
    ph = c.tau + 0.3 * c.TB;
  let end = 0;
  for (const r of chain((d) => padGen(c, d, ph), 8)) {
    const s = r.dock - ph,
      a = (TAU * r.L) / c.TA,
      m = c.meet,
      M = [m[0] * Math.cos(a) - m[1] * Math.sin(a), m[0] * Math.sin(a) + m[1] * Math.cos(a), m[2]],
      P = walk(c, mod(s, c.TB)),
      off = Math.hypot(P[0] - M[0], P[1] - M[1], P[2] - M[2]);
    n++;
    if (r.L < end || off > c.far + 5 || Math.abs(off - r.miss) > 5) {
      bad++;
      console.log("BAD", body, orbit, tilt, "off", off, "page", r.miss, "limit", c.far);
    }
    end = r.dock;
  }
}
console.log("ground launches", n, "bad", bad);
process.exit(bad ? 1 : 0);
