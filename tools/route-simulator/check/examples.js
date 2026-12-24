// Every numbered example of the page, Ideal as a supply route and as a looped mission and Today's game, against the launches written down in examples.json: what a change of the
// rules moves shows up here. The numbers of the examples never change.
//   node check/examples.js          compare (under 2 seconds)
//   node check/examples.js --write  write examples.json again, after a change that was meant
const fs = require("fs"),
  path = require("path");
require("./rules.js")();
const FILE = path.join(__dirname, "examples.json"),
  RUNS = 4,
  one = (v) => Math.round(v * 10) / 10;
// one ship: launch and end, then for every trip [leaves, start of the path, end of it, docks], the parts and how long they take (s),
// extra fuel (m/s), and how far it is from its place (km; "lost" when that is another part of space)
const ship = (r) => ({
  at: [r.L, r.end].map(Math.round),
  legs: r.o.map((z) => [z.L, z.G, z.E, z.dock].map((t) => Math.round(t - r.L)).join(" ")).join(", "),
  parts: r.ph.map((p) => `${p.k} ${Math.round(p.b - p.a)}`).join(", "),
  ...(r.o.some((z) => one(z.x)) ? { fuel: r.o.map((z) => one(z.x)).join(" ") } : {}),
  ...(r.o.some((z) => z.miss || z.miss0)
    ? { miss: r.o.map((z) => [z.miss0 || 0, z.miss || 0].map((m) => (m >= 1e9 ? "lost" : one(m / 1e3))).join(" ")).join(", ") }
    : {}),
});
const out = {};
let n = 0;
for (const [name, stops, system = STOCK] of EXR) {
  if (!stops) continue;
  useSystem(system);
  const S = stops(),
    fly = (replay) => {
      useReplay(replay);
      const R = build(S, false);
      setEnds(R, S);
      return R;
    },
    R = fly("route"),
    e = { how: methods(R).map((m) => m.id).join(", "), ideal: runsNew(R, RUNS).map(ship), today: notToday(R) ? [] : runsOld(R, RUNS).map(ship) };
  out[++n + ". " + name] = { ...e, loop: runsNew(fly("loop"), RUNS).map(ship) };
}
const line = (o) => JSON.stringify(o),
  text =
    "{\n" +
    Object.entries(out)
      .map(([k, e]) => `${line(k)}: {"how": ${line(e.how)},\n${["ideal", "loop", "today"].map((v) => ` ${line(v)}: [${e[v].map((r) => "\n  " + line(r)).join(",")}]`).join(",\n")}}`)
      .join(",\n") +
    "\n}\n";
if (process.argv[2] == "--write") {
  fs.writeFileSync(FILE, text);
  console.log("wrote check/examples.json");
} else {
  // the last digit may differ from one machine to the next
  const cut = (s) => s.match(/-?\d+(\.\d+)?|[^\d-]+|-/g) || [],
    same = (a, b) =>
      typeof a == "string"
        ? typeof b == "string" && cut(a).length == cut(b).length && cut(a).every((x, i) => x == cut(b)[i] || Math.abs(x - cut(b)[i]) < 1.01)
        : typeof a == "number"
          ? Math.abs(a - b) < 1.01
          : !!b && Object.keys({ ...a, ...b }).every((k) => k in a && k in b && same(a[k], b[k]));
  const want = JSON.parse(fs.readFileSync(FILE, "utf8"));
  let bad = 0;
  for (const k of Object.keys({ ...want, ...out }))
    for (const v of ["how", "ideal", "loop", "today"]) {
      const a = (want[k] || {})[v],
        b = (out[k] || {})[v];
      if (a && b && same(a, b)) continue;
      bad++;
      console.log(`BAD ${k}, ${v}`);
      if (v == "how" || !a || !b) console.log("  was", line(a), "\n  is ", line(b));
      else {
        const i = a.concat(b).findIndex((_, i) => !a[i] || !b[i] || !same(a[i], b[i]));
        console.log(`  ship ${i + 1} was`, line(a[i]), "\n  ship " + (i + 1) + " is ", line(b[i]));
      }
    }
  console.log("examples", n, "bad", bad);
  process.exit(bad ? 1 : 0);
}
