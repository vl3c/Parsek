// Ground launches of the detail view, checked with a second way to find the station: step along its orbit second by second.
const fs = require("fs"),
  path = require("path");
const src = (f) => fs.readFileSync(path.join(__dirname, "..", "src", f), "utf8");
eval((src("model.js") + src("ground.js")).replace(/^const /gm, "var ").replace(/^let /gm, "var "));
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
