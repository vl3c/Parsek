// Play follows the ship: on screen it moves at about PACE pixels a second, never slower than SLOW or faster than FAST; a short
// line across the picture takes a little longer. VIEW: half
// the width of the picture. STOP: the least seconds that a stop takes.
const PACE = 210,
  SLOW = 130,
  FAST = 290,
  VIEW = 226,
  STOP = 1.2;
// the next moment to show, dt seconds after u. a, b: the ends of this part; at: where the ship is; m: what the picture holds;
// lap: the time of one lap, of which `keep` laps are shown at either end of a long part and the rest is left out
// least: the shortest time for this part, z: the same for a stop, where the ship may stand still
function pace({ a, b, at, m, lap, keep, z, least }, u, dt) {
  if (lap && u > a + keep * lap && b - u > (keep + 1) * lap) u += Math.floor((b - u) / lap - keep) * lap;
  if (!dt) return u;
  if (!at(u)) return u + (dt * (b - a)) / z;
  // The ship may be out of sight on a stretch of the part: that is no way on the screen.
  const px = (x, y) => {
      const v = at(x),
        w = at(y);
      return v && w ? (Math.hypot(v[0] - w[0], v[1] - w[1]) * VIEW) / m : 0;
    },
    c = Math.min(b - a, lap || Infinity);
  let len = 0;
  for (let i = 0; i < 40; i++) len += px(a + (c * i) / 40, a + (c * (i + 1)) / 40);
  const f = least ? Math.min(1, len / PACE / least) || 1 : 1;
  let d = (dt * c) / Math.max(len / PACE / f, z || 0.05);
  for (let i = 0; i < 60 && px(u, u + d) > FAST * f * dt; i++) d *= 0.85;
  if (!z) for (let i = 0; i < 60 && u + d < b && at(u + d) && px(u, u + d) < SLOW * f * dt; i++) d *= 1.15;
  return u + d;
}
