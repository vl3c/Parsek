// The two pictures of "Pushed station": where the station, the ship and the recorded place of the station are at a second, and where each picture draws
// them. No page needed, so check/push.js looks at the same numbers as the player.
//
// Both pictures stand still and turn everything the same way round, counterclockwise, with the dock at the top. The second one is the last part of the
// first one, larger, with the heights over the recorded orbit enlarged more than the distances along it.
const NEAR_W = 560,
  NEAR_H = 520,
  NEAR_HIGH = 120; // px: the largest height in the second picture
// goes: when the ship is shown from, till: until when, s from the dock
function sights(f, g, loop, from, till) {
  function places(s) {
    const now = fly(f.mu, g.now, s),
      then = fly(f.mu, f.then, s),
      rec = s > 0 ? then : fly(f.mu, f.end, s);
    let ship = null;
    if (s >= from) {
      if (g.how == "far") ship = loop ? rec : null;
      else if (s > 0) ship = g.how == "same" ? rec : now;
      else if (g.how == "aim") ship = s < g.aimed.from ? rec : fly(f.mu, [g.aimed.p, g.aimed.v], s - g.aimed.from);
      else if (g.how == "slide") ship = [add2(rec[0], add2(now[0], then[0], -1), smooth((s + g.lead) / g.lead)), rec[1]];
      else ship = rec;
    }
    return { now, then, rec, ship };
  }
  const T = per(f.mu, 1 / (2 / len(g.now[0]) - (g.now[1][0] ** 2 + g.now[1][1] ** 2) / f.mu)),
    R = Math.max(f.rs, ...[0, 0.25, 0.5, 0.75].map((u) => len(fly(f.mu, g.now, T * u)[0]))),
    k = 228 / R,
    map = (p) => [280 - k * p[1], 262 - k * p[0]];
  // The second picture goes back to where the recorded path is about as far under the orbit as the station is off it, and to the start of a slide.
  const turn = TAU / f.TA,
    high = (p) => len(p) - f.rs,
    off = Math.max(Math.abs(high(g.now[0])), 1),
    first = Math.min(-from, 0.12 * f.TA);
  let back = 0.03 * first;
  while (back < first && high(places(-back).rec[0]) > -1.2 * off) back += 0.01 * first;
  if (g.how == "slide") back = Math.max(back, Math.min(-from, 0.18 * f.TA, 1.1 * g.lead));
  const wide = turn * back;
  let big = 1;
  for (let i = 0; i <= 40; i++) for (const w of ["now", "rec", "ship"]) ((p) => p && (big = Math.max(big, Math.abs(high(p[0])))))(places(-back * (1 - i / 40))[w]);
  const r = Math.min(370 / Math.sin(wide), 290 / (1 - Math.cos(wide)), (NEAR_HIGH * f.rs) / big),
    x0 = Math.min(190, NEAR_W - 20 - r * Math.sin(wide)),
    after = Math.min(till, 120 / ((r + NEAR_HIGH) * turn)),
    to = (p, up) => {
      const a = Math.atan2(p[1], p[0]);
      return Math.abs(a) < 1.5 ? [x0 - (r + up * high(p)) * Math.sin(a), 70 + up * Math.max(0, high(g.now[0])) + r - (r + up * high(p)) * Math.cos(a)] : null;
    };
  // As much larger as fits, but so that nothing that flies to the left is drawn going to the right.
  let up = NEAR_HIGH / big; // px for a meter of height
  const seen = Array.from({ length: 61 }, (_, i) => places(-back * (1 - i / 60))),
    leftward = () =>
      ["now", "rec", "ship"].every((w) => seen.every((p, i) => !i || !p[w] || !seen[i - 1][w] || (([a, b]) => !a || !b || b[0] < a[0] - 1e-3)([to(seen[i - 1][w][0], up), to(p[w][0], up)])));
  while (up > r / f.rs && !leftward()) up = Math.max(r / f.rs, 0.8 * up);
  const near = (p) => to(p, up),
    y0 = 70 + up * Math.max(0, high(g.now[0]));
  return { T, k, places, map, near, middle: [x0, y0 + r], back, after, larger: (up * f.rs) / r, scale: r / f.rs };
}
