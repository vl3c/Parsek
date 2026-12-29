// Reads the pictures of "Two stations in detail" off the page: its examples, then every body with two orbits and with a launch site, and every
// body to every other. For the first flights, in both timings that the tab has: A, B and the ship go round counterclockwise at the rate of
// their orbits, the ship leaves from where A is and docks where B is, in the large picture and in the two small ones, and Play only goes on.
const P = require("./page.js")(),
  { O } = P.RT,
  TAU = 2 * Math.PI,
  FLIGHTS = 3,
  // of every stretch of a flight, fewer where it is no example of the tab
  LOOKS = 8;
// 2/3: the second third of it
const [part, of] = (process.argv[2] || "1/1").split("/").map(Number);
let bad = 0,
  looks = 0;
const seen = {},
  wrong = (what, ...at) => {
    bad++;
    if ((seen[what] = (seen[what] || 0) + 1) <= 4) console.log(`${what}: ${at.join(" ")}`);
  };
const turned = (a, b) => ((((b - a) % TAU) + 3 * Math.PI) % TAU) - Math.PI,
  gap = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1]),
  middle = (svg) => /<circle cx="(\S+)" cy="(\S+)"/.exec(svg).slice(1, 3).map(Number),
  // where a mark of the large picture is, null when it is not shown
  place = (id) => {
    const e = P.get(id),
      m = /translate\((\S+) (\S+)\)/.exec(e.getAttribute("transform") || "");
    return e.style.display == "none" || !m ? null : [+m[1], +m[2]];
  };
P.go("#1&two=Kerbin,o,100;Mun,o,20");
const NAMES = P.run("NAMES.filter((n) => n != DOT)"),
  setups = Array.from({ length: P.run("EX.length") }, (_, i) => `EX[${i}]()`);
for (const b of NAMES) {
  const o = `O["${b}"]`;
  setups.push(`make("${b}", ${o}.lo, "${b}", ${o}.mid)`, `make("${b}", ${o}.mid, "${b}", ${o}.lo)`, `same("${b}", [${o}.lo, ${o}.lo], [${o}.lo, ${o}.mid], 50, 70)`);
  if (P.run(`hasGround("${b}")`)) setups.push(`pad("${b}", [${o}.mid, ${o}.mid])`);
  for (const n of NAMES) if (n != b) setups.push(`make("${b}", ${o}.lo, "${n}", O["${n}"].mid)`);
}

const EXAMPLES = P.run("EX.length");
for (const [k, setup] of setups.entries()) {
  if (k % of != part % of) continue;
  const few = k < EXAMPLES ? LOOKS : 3;
  P.run(`use(${setup})`);
  const kind = P.run("cur.kind"),
    cross = kind == "cross",
    ids = cross ? ["g1", "g2", "gt"] : ["ga", "gb", "gs"];
  for (const mode of cross ? ["new"] : ["new", "ex"]) {
    P.run(`mode = "${mode}"`);
    const R = P.run("RS()") || [],
      many = k < EXAMPLES ? FLIGHTS : 2,
      centre = cross ? [280, 172] : middle(P.get("orb").innerHTML),
      dir = (p) => Math.atan2(centre[1] - p[1], p[0] - centre[0]),
      frame = (t) => {
        P.run(`t = ${t}; frame()`);
        looks++;
        return ids.map(place);
      },
      { TA, TB, T1, T2 } = P.run("({ TA: cur.TA, TB: cur.TB, T1: cur.k1 && O[cur.k1].T, T2: cur.k2 && O[cur.k2].T })");
    if (!R.length && mode == "new" && !P.run("NOTE")) wrong("has no flight and does not say why", setup);
    let before = 0;
    for (const [i, r] of R.slice(0, many).entries()) {
      const at = `${setup}${mode == "ex" ? ", today's timing" : ""}, flight ${i + 1}`,
        from = before;
      before = r.dock;
      if (r.L < from) continue; // the picture follows the flight before it until that has docked
      for (const [a, b] of [[from + 1, r.L - 1], [r.L + 1, r.G - 1], [r.G + 1, r.E - 1], [r.E + 1, r.dock - 1]]) {
        if (b < a + 2) continue;
        for (let j = 0; j < few; j++) {
          const t = a + ((b - a) * (j + 0.5)) / few,
            // today's timing shows a long wait at the dock lap by lap
            hops = mode == "ex" && r.L - t > TA,
            h = Math.min((b - a) / 40, Math.min(TA || Infinity, TB || Infinity, r.E - r.G) / 60),
            [x, y] = [frame(t), frame(t + h)];
          x.forEach((p, n) => {
            const q = y[n];
            if (hops || !p || !q || gap(p, centre) < 20) return;
            // the pictures are rounded to a tenth of a point
            if (turned(dir(p), dir(q)) * gap(p, centre) < -0.25) wrong("goes round clockwise", at, ids[n]);
          });
        }
      }
      const [start, end] = cross ? [frame(r.G + 1), frame(r.E - 1)] : [frame(r.L + 1), frame(r.dock - 1)];
      if (!start[2] || gap(start[2], start[0]) > 3) wrong("leaves from beside A", at, JSON.stringify(start));
      if (!end[2] || gap(end[2], end[1]) > 3) wrong("arrives beside B", at, JSON.stringify(end));
      if (cross) {
        // a lap of the body later it is back at its place
        [T1, T2].forEach((T, n) => {
          if (!T || r.G + T > P.run("END")) return;
          const [p, q] = [frame(r.G + 1)[n], frame(r.G + 1 + T)[n]];
          if (gap(p, q) > 1.5) wrong("goes round at another rate", at, ids[n]);
        });
        for (const [id, a, b, who, T] of [["pa", r.L, r.G, "A", TA], ["pb", r.E, r.dock, "B", TB]]) {
          if (b - a < 60) continue;
          const see = (t) => {
            frame(t);
            const svg = P.get(id).innerHTML;
            return { m: P.marks(svg), c: middle(svg) };
          };
          for (let j = 0; j < few; j++) {
            const t = a + 1 + ((b - a - 2) * (j + 0.5)) / few,
              [p, q] = [see(t), see(Math.min(b - 0.5, t + T / 60))];
            for (const n of ["Ship", who]) {
              const [u, v] = [p.m[n], q.m[n]];
              if (!u || !v) wrong("is not in the small picture", at, n);
              else if (turned(Math.atan2(p.c[1] - u[1], u[0] - p.c[0]), Math.atan2(q.c[1] - v[1], v[0] - q.c[0])) < -0.005) wrong("goes round clockwise in the small picture", at, n);
            }
          }
          const { m } = see(who == "A" ? a + 0.5 : b - 0.5);
          if (m.Ship && m[who] && gap(m.Ship, m[who]) > 4) wrong("is not at the station in the small picture", at, who);
        }
      }
    }
  }
}
// Play of its examples: on and on for a minute, and from shortly before the end to the end
for (let i = 0; i < EXAMPLES; i++)
  if (i % of == part % of)
  for (const mode of ["new", "ex"]) {
    P.run(`stop(); use(EX[${i}]())`);
    if (mode == "ex" && P.run("cur.kind") == "cross") continue;
    P.run(`mode = "${mode}"`);
    for (const from of ["0", "till() - (RS()[0].dock - RS()[0].L) / 3"]) {
      P.run("stop(); t = 0");
      P.press("play");
      P.run(`t = ${from}`);
      let t = P.run("t"),
        n = 0,
        on = true;
      for (; on && n < 1200; n++) {
        on = P.play(0.05);
        const u = P.run("t");
        if (u <= t && on) wrong("does not go on in Play", `EX[${i}]`, mode, u);
        t = u;
      }
      looks += n;
      if (from != "0" && on) wrong("does not come to the end in Play", `EX[${i}]`, mode);
    }
  }
console.log(`${setups.filter((_, k) => k % of == part % of).length} setups, ${looks} pictures, bad ${bad}`);
process.exitCode = bad ? 1 : 0;
