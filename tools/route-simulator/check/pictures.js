// Reads the pictures of "Whole routes" off the page: in every part of the first flights, in the picture that follows the ship and in that of
// every body around it, as a supply route and as a looped mission, Ideal and Today's game.
//   node pictures.js 2/4         the second quarter of the numbered examples
//   node pictures.js 57 60       these examples, or an address of the page
//   node pictures.js trips 1/40  every fortieth trip of the tab "All trips", 1/3 to 3/3: all of them (some minutes each)
//   node pictures.js trips 1/40 opm   the same among other planets, Ideal only
const P = require("./page.js")(),
  { RT } = P,
  { O } = RT,
  TAU = 2 * Math.PI,
  DEG = 180 / Math.PI,
  EXAMPLES = (P.get("rex").innerHTML.match(/data-i=/g) || []).length,
  SHIPS = 3, // of every page
  LOOKS = [0.04, 0.5, 0.96], // of every part
  CENTRE = [280, 260];
const args = process.argv.slice(2),
  trips = args[0] == "trips" && args.shift(),
  [part, of] = /\//.test(args[0] || "") ? args.shift().split("/").map(Number) : [1, 1],
  system = trips && args[0] ? "&" + args.shift() : "",
  mine = (_, i) => (i + 1) % of == part % of;
if (system) P.go("#1" + system);
// the addresses of the pages, without what is replayed
const PAGES = trips
  ? RT.trips.filter(mine).map((t) => `#stops=${t.S().map((s) => [s.b, ...(s.g ? ["g", s.lat, s.lon] : ["o", s.h])].join(",")).join(";")}${system}`)
  : args.length ? args.map((n) => (n[0] == "#" ? n : "#" + n)) : Array.from({ length: EXAMPLES }, (_, i) => `#${i + 1}`).filter(mine);
const turned = (a, b) => ((((b - a) % TAU) + 3 * Math.PI) % TAU) - Math.PI, // from one direction to another, counterclockwise
  dir = (v) => Math.atan2(v[1], v[0]),
  size = (v) => Math.hypot(v[0], v[1]),
  sub = (a, b) => [a[0] - b[0], a[1] - b[1]],
  px = (m) => [m[0] - CENTRE[0], CENTRE[1] - m[1]], // a mark, seen from the middle of the picture, up being up
  { the, truly } = RT;
let bad = 0,
  looks = 0;
const seen = {};
const wrong = (what, ...at) => {
  bad++;
  if ((seen[what] = (seen[what] || 0) + 1) <= 4) console.log(`${what}: ${at.join(" ")}`);
};
const PASS = ["in", "out", "past", "i", "o", "p"],
  AT_STOP = ["load", "wait", "l", "g", "w ground"];
// where the page has a body, and how fast it goes
const placeOf = (b, u, today) => (today ? truly(b, u) : [O[b].a * Math.cos(RT.bang(b, u)), O[b].a * Math.sin(RT.bang(b, u))]),
  speedOf = (at, u, d) => {
    const [a, b] = [at(u), at(u + d)];
    return a && b && sub(b, a).map((x) => x / d);
  };
// how far a point is from a line of the picture
const beside = (m, L) => {
  let least = Infinity;
  for (let i = 1; i < L.length; i++) {
    const a = L[i - 1],
      q = sub(L[i], a),
      t = Math.max(0, Math.min(1, ((m[0] - a[0]) * q[0] + (m[1] - a[1]) * q[1]) / (q[0] ** 2 + q[1] ** 2 || 1)));
    least = Math.min(least, Math.hypot(a[0] + t * q[0] - m[0], a[1] + t * q[1] - m[1]));
  }
  return least;
};

// ---- round the body: counterclockwise as everything in these planets does, but for a pass, which may go by on the other side, all the way
function turning(p, kind, b, at) {
  let on = 0,
    back = 0;
  for (let i = 0; i < 16; i++) {
    const u = p.a + ((p.b - p.a) * (i + 0.5)) / 16,
      a = RT.ship(p, u);
    if (!a) continue;
    // a short step, and how much of this part it stands for
    const lap = TAU * Math.sqrt(size(a) ** 3 / O[b].mu),
      h = Math.min((p.b - p.a) / 40, lap / 60),
      c = RT.ship(p, Math.min(p.b, u + h));
    if (!c) continue;
    const t = turned(dir(a), dir(c)) * DEG * Math.min((p.b - p.a) / 16 / h, 60);
    if (t > 0) on += t;
    else back -= t;
  }
  // the curves of the game run through points, and far out it corrects its way, which leaves a pass a few degrees
  if (PASS.includes(kind) ? Math.min(on, back) > 4 + 0.1 * Math.max(on, back) : back > 0.5) wrong("flies clockwise", at, `${back.toFixed(1)} degrees, ${on.toFixed(1)} the other way`);
}
// ---- one part and the next, round the same body: from the same place. Into and out of a body's space: there where the body is, and in the same
// direction, but for the corner that the page tells
function joins(q, p, today, at) {
  const [b, c] = [RT.frameOf(q), RT.frameOf(p)],
    [s, t] = [RT.ship(q, q.b), RT.ship(p, p.a)];
  if (!s || !t) return;
  if (b == c) {
    const off = size(sub(s, t));
    // a jump of the game itself is shown, and said under the chart
    if (off > 0.03 * size(t) + 2e4 && !(today && /jumps/.test(P.get("rfig").innerHTML))) wrong("jumps", at, `${(off / 1e3).toFixed(0)} km`);
    return;
  }
  const [inner, outer, u] = O[c].par == b ? [c, b, p.a] : O[b].par == c ? [b, c, p.a] : [];
  if (!inner) return;
  const far = O[c].par == b ? s : t,
    off = size(sub(far, placeOf(inner, u, today))),
    { l, bend = 0, turned: by = 0, out = 0 } = p.r,
    // the corner of a way in is at the edge of the space it lands in, or of the planet of the moon it comes to; that of a way out where it starts
    told = today ? 0 : inner == c ? (inner == l.Y.b ? bend : by) : -out;
  // a few points of the picture
  if (off > 1.5 * O[inner].soi + 0.03 * O[inner].a && !(today && [p, q].some((x) => x.game.corner || x.game.kind[0] == "w"))) wrong("changes the picture away from the body", at, inner, (off / O[inner].soi).toFixed(1));
  if (today || [p, q].some((x) => ["load", "wait", "off", "past"].includes(x.k)) || (!q.way && !p.way)) return;
  // an orbit is drawn from its own first moment: the ship comes to the body itself, and circles it in the next picture
  if ((inner == c ? p : q).k.startsWith("circ")) return;
  const h = Math.min(200, (q.b - q.a) / 500, (p.b - p.a) / 500),
    body = speedOf((x) => placeOf(inner, x), u, h);
  let v = speedOf((x) => RT.ship(q, x), q.b - h, h),
    w = speedOf((x) => RT.ship(p, x), p.a, h);
  if (inner == c) v = sub(v, body);
  else w = sub(w, body);
  const corner = turned(dir(v), dir(w)) * DEG;
  if (Math.abs(turned(corner / DEG, told / DEG)) * DEG > 25) wrong("comes from another side than it flew to", at, `${corner.toFixed(0)} degrees, told ${told.toFixed(0)}`);
}
// ---- the picture at one moment
function picture(p, u, me, today, at, all) {
  const b = RT.frameOf(p),
    kind = p.game ? p.game.kind : p.k,
    s = RT.ship(p, u);
  RT.view("auto");
  RT.set(u);
  const svg = P.get("rorb").innerHTML,
    m = P.marks(svg);
  looks++;
  if (!svg.includes(`Around ${the(b)}<`)) wrong("has another body in the middle", at);
  if (!s) return;
  if (!m[me]) return wrong("does not show the ship", at);
  const ship = px(m[me]),
    k = size(ship) / size(s);
  if (size(ship) > 5 && Math.abs(turned(dir(ship), dir(s))) * size(ship) > 1) wrong("shows the ship elsewhere", at);
  for (const n in O) {
    if (!m[n] || O[n].par != b) continue;
    const real = placeOf(n, u, today),
      there = px(m[n]);
    if (Math.abs(turned(dir(there), dir(real))) * size(there) > 1) wrong("shows a body elsewhere", at, n);
    if (size(ship) > 40 && Math.abs(size(there) / size(real) / k - 1) > 0.04 + 2 / size(there)) wrong("has two scales", at, n);
  }
  const line = [...svg.matchAll(/<path d="([^"]*)" class="cir"/g)].map(([, d]) => [...d.matchAll(/[ML](\S+) ([^ML]+)/g)].map(([, x, y]) => [+x, +y])).filter((L) => L.length > 1);
  if (line.length && Math.min(...line.map((L) => beside(m[me], L))) > 4) wrong("draws the way beside the ship", at);
  if (AT_STOP.includes(kind) && size(ship) > 12) {
    const stops = Object.keys(m).filter((n) => /^\d+$/.test(n) || n == "Mother ship");
    if (!stops.some((n) => size(sub(m[n], m[me])) < 4)) wrong("draws the ship away from its stop", at);
  }
  // in the picture of a body further out it is at the body whose space it is in
  if (!all) return;
  const views = [...P.get("rvw").innerHTML.matchAll(/data-v="([^"]+)"/g)].map(([, v]) => v);
  for (let c = b, v = O[b].par; v; c = v, v = O[v].par) {
    if (!views.includes(v)) continue;
    RT.view(v);
    const z = P.marks(P.get("rorb").innerHTML);
    looks++;
    if (!z[me] || !z[c]) wrong("loses the ship or its body", at, "in the picture of", v);
    else if (size(sub(z[me], z[c])) > 1) wrong("draws the ship away from its body", at, "in the picture of", v);
  }
}

for (const start of PAGES)
  for (const loop of [false, true])
    for (const today of [false, true]) {
      const page = `${start}${loop ? "&loop" : ""}${today ? "&today" : ""}`;
      P.go(page);
      const K = RT.K,
        real = today && RT.RU.game && RT.RU.game.Q;
      if (today && !real) continue;
      K.slice(0, SHIPS).forEach((r, i) => {
        if (real && !r.drawn) return;
        const me = (loop ? "Copy" : "Ship") + (K.length > 1 ? ` ${i + 1}` : "");
        r.ph.forEach((p, j) => {
          const kind = p.game ? p.game.kind : p.k,
            at = `${page} flight ${i + 1}, part ${j + 1} (${kind}, ${RT.frameOf(p)})`;
          if (kind[0] != "w" || kind == "wait") turning(p, kind, RT.frameOf(p), at);
          if (j) joins(r.ph[j - 1], p, !!real, at);
          for (const f of LOOKS) {
            const u = p.a + (p.b - p.a) * f;
            // while two are under way the page follows the older one
            if (K.findIndex((z) => u <= z.end) == i) picture(p, u, me, !!real, at, f == LOOKS[1]);
          }
        });
      });
    }
// Play of the same pages: the time only goes on, no flight and no part is left out, and at the end it stops: after the
// last flight that the map can show
for (const start of trips ? [] : PAGES)
  for (const page of [start, `${start}&loop&today`]) {
    P.go(page);
    const K = RT.K;
    if (!K.length) continue;
    RT.blind = true;
    P.press("rplay");
    let was = RT.T,
      on = true,
      part = 0;
    const parts = [...K[0].ph, ...(K[1] && K[1].drawn !== false && K[1].L >= K[0].end ? K[1].ph.slice(0, 1) : [])],
      shown = new Set();
    for (let i = 0; on && i < 6000; i++) {
      on = P.play(0.1);
      const t = RT.T;
      if (t < was || (t == was && on)) wrong("goes back or stands still in Play", page, was, t);
      parts.forEach((p, k) => t >= p.a && t <= p.b + 0.02 && shown.add(k));
      was = t;
      if (t > Math.max(...parts.map((p) => p.b))) break;
      part++;
    }
    RT.blind = false;
    looks += part;
    parts.forEach((p, k) => shown.has(k) || p.b - p.a < 5 || wrong("leaves a part out in Play", page, `part ${k + 1} (${p.game ? p.game.kind : p.k}, ${RT.frameOf(p)}, ${(p.b - p.a).toFixed(0)} s)`));
  }
console.log(`${PAGES.length} ${trips ? "trips" : "examples"}, ${looks} pictures, bad ${bad}`);
process.exitCode = bad ? 1 : 0;
